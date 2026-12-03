using System.Globalization;
using NetMap.Shared;

namespace NetMap.Agent;

/// <summary>Leitura de um sensor SNMP: nobreak (<see cref="Power"/>) ou temperatura (°C).</summary>
public sealed record SensorReading(PowerStatus? Power, double? TemperatureC);

/// <summary>O que o sensor diz sobre o equipamento. <see cref="Status"/> null = nada a apontar.</summary>
/// <param name="Key">Mesmo conteúdo sem números: carga/autonomia/temperatura variando sozinhas não geram envio.</param>
public sealed record SensorOutcome(DeviceStatus? Status, string? Reason, string Key)
{
    public static readonly SensorOutcome None = new(null, null, "");
}

/// <summary>
/// Regras do nobreak e do sensor de temperatura, com histerese (uma instância por equipamento).
/// <list type="bullet">
/// <item>Nobreak: "na bateria" ou bateria baixa/esgotada ⇒ Down; só muda depois de <see cref="UpsPollsToChange"/>
/// leituras seguidas iguais (uma piscada na rede elétrica não vira alerta). Na rede elétrica com carga abaixo de
/// WarnBelow (padrão <see cref="DefaultWarnBelow"/> %) ⇒ Degraded; sai quando a carga chega a WarnBelow + <see cref="ChargeExitMargin"/>.</item>
/// <item>Temperatura: ≥ CriticalAbove ⇒ Down; ≥ WarnAbove ⇒ Degraded; cada nível só sai quando cai
/// <see cref="TemperatureExitMargin"/> °C abaixo do limite.</item>
/// </list>
/// </summary>
public sealed class SensorState
{
    public const int UpsPollsToChange = 2;
    public const double DefaultWarnBelow = 30;
    public const double ChargeExitMargin = 5;
    public const double TemperatureExitMargin = 1;

    public const string BatteryUnknown = "Desconhecido";
    public const string BatteryNormal = "Normal";
    public const string BatteryLow = "Bateria baixa";
    public const string BatteryDepleted = "Bateria esgotada";
    public const string BatteryFault = "Bateria com falha";

    private bool _alarm;
    private int _alarmStreak;
    private PowerStatus? _lastAlarmPower;
    private bool _lowCharge;
    private int _tempLevel;

    public SensorReading? Reading { get; private set; }
    public SensorOutcome Outcome { get; private set; } = SensorOutcome.None;

    public void Apply(SensorReading reading, SensorSettings settings)
    {
        Reading = reading;
        Outcome = settings.Kind == SensorKind.Ups ? ApplyUps(reading.Power, settings) : ApplyTemperature(reading.TemperatureC, settings);
    }

    private SensorOutcome ApplyUps(PowerStatus? p, SensorSettings s)
    {
        if (p is null) return SensorOutcome.None;
        var raw = IsAlarm(p);
        if (raw != _alarm)
        {
            if (++_alarmStreak >= UpsPollsToChange) { _alarm = raw; _alarmStreak = 0; }
        }
        else _alarmStreak = 0;
        if (raw) _lastAlarmPower = p;

        var warnBelow = s.WarnBelow ?? DefaultWarnBelow;
        _lowCharge = p.ChargePercent is { } c && warnBelow > 0 && c < (_lowCharge ? warnBelow + ChargeExitMargin : warnBelow);

        if (_alarm)
        {
            // Saindo do alarme (1ª leitura normal): mantém o texto da última leitura em alarme.
            var shown = raw ? p : _lastAlarmPower ?? p;
            return new SensorOutcome(DeviceStatus.Down, AlarmReason(shown), $"ups|{shown.OnBattery}|{shown.BatteryStatus}");
        }
        if (_lowCharge)
            return new SensorOutcome(DeviceStatus.Degraded, $"Bateria do nobreak em {p.ChargePercent}%", "ups-charge");
        return SensorOutcome.None;
    }

    private static bool IsAlarm(PowerStatus p) => p.OnBattery || p.BatteryStatus is BatteryLow or BatteryDepleted;

    private static string AlarmReason(PowerStatus p)
    {
        var parts = new List<string>();
        if (p.OnBattery) parts.Add("Nobreak na bateria (queda de energia)");
        if (p.BatteryStatus is BatteryLow or BatteryDepleted) parts.Add(p.BatteryStatus);
        if (p.ChargePercent is { } c) parts.Add($"{c}%");
        if (p.MinutesRemaining is { } m) parts.Add($"{m} min");
        return string.Join(" · ", parts);
    }

    private SensorOutcome ApplyTemperature(double? t, SensorSettings s)
    {
        if (t is not { } v) return SensorOutcome.None;
        var prev = _tempLevel;
        _tempLevel =
            s.CriticalAbove is { } crit && v >= (prev >= 2 ? crit - TemperatureExitMargin : crit) ? 2 :
            s.WarnAbove is { } warn && v >= (prev >= 1 ? warn - TemperatureExitMargin : warn) ? 1 : 0;

        return _tempLevel switch
        {
            2 => new SensorOutcome(DeviceStatus.Down, $"Temperatura {Num(v)} °C (crítico ≥ {Num(s.CriticalAbove!.Value)} °C)", "temp:2"),
            1 => new SensorOutcome(DeviceStatus.Degraded,
                $"Temperatura {Num(v)} °C (atenção ≥ {Num(s.WarnAbove ?? s.CriticalAbove!.Value)} °C)", "temp:1"),
            _ => SensorOutcome.None,
        };
    }

    /// <summary>Número com vírgula decimal (pt-BR), sem depender da cultura instalada no servidor: 41.5 → "41,5"; 33 → "33".</summary>
    public static string Num(double v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
}
