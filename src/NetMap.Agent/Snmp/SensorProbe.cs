using System.Globalization;
using Lextm.SharpSnmpLib;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

public interface ISensorProbe
{
    /// <summary>Lê o nobreak ou o sensor de temperatura. Lança exceção se o equipamento não respondeu ou não tem os dados.</summary>
    Task<SensorReading> ReadAsync(AgentDevice device, CancellationToken ct);
}

/// <summary>
/// Sensores por SNMP (não depende do tipo do equipamento, só de <see cref="AgentDevice.Sensor"/>):
/// <list type="bullet">
/// <item>Nobreak: UPS-MIB (RFC 1628), padrão na maioria das placas SNMP (inclusive nacionais: SMS, NHS, Ragtech).
/// Placas APC sem UPS-MIB: PowerNet-MIB.</item>
/// <item>Temperatura: GET do OID configurado (número inteiro ou texto), dividido por Divisor.</item>
/// </list>
/// </summary>
public sealed class SensorProbe(ISnmpClient snmp) : ISensorProbe
{
    // UPS-MIB (RFC 1628)
    public const string UpsBatteryStatus = "1.3.6.1.2.1.33.1.2.1.0";
    public const string UpsSecondsOnBattery = "1.3.6.1.2.1.33.1.2.2.0";
    public const string UpsMinutesRemaining = "1.3.6.1.2.1.33.1.2.3.0";
    public const string UpsChargeRemaining = "1.3.6.1.2.1.33.1.2.4.0";
    public const string UpsOutputSource = "1.3.6.1.2.1.33.1.4.1.0";
    // PowerNet-MIB (APC)
    public const string ApcBatteryStatus = "1.3.6.1.4.1.318.1.1.1.2.1.1.0";
    public const string ApcOutputStatus = "1.3.6.1.4.1.318.1.1.1.4.1.1.0";
    public const string ApcBatteryCapacity = "1.3.6.1.4.1.318.1.1.1.2.2.1.0";
    public const string ApcRunTimeRemaining = "1.3.6.1.4.1.318.1.1.1.2.2.3.0";

    public async Task<SensorReading> ReadAsync(AgentDevice device, CancellationToken ct)
    {
        if (device.Snmp is null) throw new InvalidOperationException("Equipamento sem SNMP configurado");
        if (device.Sensor is null) throw new InvalidOperationException("Equipamento sem sensor configurado");
        var target = new SnmpTarget(device.Ip, device.Snmp);
        return device.Sensor.Kind switch
        {
            SensorKind.Ups => new SensorReading(await ReadUpsAsync(target, ct), null),
            _ => new SensorReading(null, await ReadTemperatureAsync(target, device.Sensor, ct)),
        };
    }

    private async Task<PowerStatus> ReadUpsAsync(SnmpTarget target, CancellationToken ct)
    {
        // A 1ª leitura lança exceção se o nobreak não respondeu (falha de SNMP); as demais só faltam se o OID não existe.
        var battery = ToLong(await snmp.GetAsync(target, UpsBatteryStatus, ct));
        if (battery is null) return await ReadApcAsync(target, ct);

        var seconds = ToLong(await snmp.GetAsync(target, UpsSecondsOnBattery, ct));
        var minutes = ToLong(await snmp.GetAsync(target, UpsMinutesRemaining, ct));
        var charge = ToLong(await snmp.GetAsync(target, UpsChargeRemaining, ct));
        var source = ToLong(await snmp.GetAsync(target, UpsOutputSource, ct));

        var status = battery switch
        {
            2 => SensorState.BatteryNormal,
            3 => SensorState.BatteryLow,
            4 => SensorState.BatteryDepleted,
            _ => SensorState.BatteryUnknown,
        };
        var onBattery = source == 5 || seconds > 0;
        return new PowerStatus(onBattery, status, Pct(charge), Int(minutes), seconds > 0 ? Int(seconds) : null);
    }

    private async Task<PowerStatus> ReadApcAsync(SnmpTarget target, CancellationToken ct)
    {
        var output = ToLong(await snmp.GetAsync(target, ApcOutputStatus, ct));
        var capacity = ToLong(await snmp.GetAsync(target, ApcBatteryCapacity, ct));
        var runtime = await snmp.GetAsync(target, ApcRunTimeRemaining, ct);
        var battery = ToLong(await snmp.GetAsync(target, ApcBatteryStatus, ct));
        if (output is null && capacity is null && battery is null)
            throw new InvalidOperationException("O equipamento não informa dados de nobreak por SNMP (UPS-MIB/PowerNet-MIB)");

        long? minutes = runtime is TimeTicks tt ? tt.ToUInt32() / 6000 : ToLong(runtime);
        var status = battery switch
        {
            2 => SensorState.BatteryNormal,
            3 => SensorState.BatteryLow,
            4 => SensorState.BatteryFault,
            _ => SensorState.BatteryUnknown,
        };
        return new PowerStatus(output == 3, status, Pct(capacity), Int(minutes), null);
    }

    private async Task<double> ReadTemperatureAsync(SnmpTarget target, SensorSettings s, CancellationToken ct)
    {
        var oid = (s.Oid ?? "").Trim().TrimStart('.');
        if (oid.Length == 0) throw new InvalidOperationException("Sensor de temperatura sem OID configurado");
        var data = await snmp.GetAsync(target, oid, ct)
                   ?? throw new InvalidOperationException($"O OID {oid} não existe neste equipamento");
        var raw = ToNumber(data) ?? throw new InvalidOperationException($"O OID {oid} não devolveu um número");
        var divisor = s.Divisor is > 0 and var d && double.IsFinite(d) ? d : 1;
        return Math.Round(raw / divisor, 1);
    }

    /// <summary>Número de um valor SNMP: inteiro, Gauge/Counter/TimeTicks ou texto ("23.5", "23,5", "23.5 C").</summary>
    public static double? ToNumber(ISnmpData? d)
    {
        if (ToLong(d) is { } l) return l;
        if (SnmpData.ToText(d) is not { } text) return null;
        var token = new string(text.Trim().TakeWhile(ch => char.IsDigit(ch) || ch is '-' or '+' or '.' or ',').ToArray()).Replace(',', '.');
        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
    }

    private static long? ToLong(ISnmpData? d) => d switch
    {
        Integer32 i => i.ToInt32(),
        Gauge32 g => g.ToUInt32(),
        Counter32 c => c.ToUInt32(),
        TimeTicks t => t.ToUInt32(),
        _ => null,
    };

    private static int? Int(long? v) => v is null or < 0 ? null : (int)Math.Min(v.Value, int.MaxValue);
    private static int? Pct(long? v) => v is null or < 0 ? null : (int)Math.Min(v.Value, 100);
}
