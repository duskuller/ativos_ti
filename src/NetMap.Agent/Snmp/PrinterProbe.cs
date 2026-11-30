using System.Globalization;
using Lextm.SharpSnmpLib;
using NetMap.Shared;

namespace NetMap.Agent.Snmp;

/// <summary>Estado lido da impressora por SNMP.</summary>
public sealed record PrinterState(IReadOnlyList<string> Alerts, IReadOnlyList<SupplyLevel> Supplies);

public interface IPrinterProbe
{
    /// <summary>Lê alertas e suprimentos. Lança exceção se a impressora não respondeu a nada.</summary>
    Task<PrinterState> ProbeAsync(AgentDevice device, CancellationToken ct);
}

public sealed class PrinterProbe(ISnmpClient snmp) : IPrinterProbe
{
    public const string OidErrorState = "1.3.6.1.2.1.25.3.5.1.2.1";   // hrPrinterDetectedErrorState
    public const string OidDeviceStatus = "1.3.6.1.2.1.25.3.2.1.5.1"; // hrDeviceStatus
    public const string OidSupplyDescr = "1.3.6.1.2.1.43.11.1.1.6.1"; // prtMarkerSuppliesDescription
    public const string OidSupplyMax = "1.3.6.1.2.1.43.11.1.1.8.1";   // prtMarkerSuppliesMaxCapacity
    public const string OidSupplyLevel = "1.3.6.1.2.1.43.11.1.1.9.1"; // prtMarkerSuppliesLevel

    public const string DeviceFailureAlert = "Impressora em falha";

    public async Task<PrinterState> ProbeAsync(AgentDevice device, CancellationToken ct)
    {
        if (device.Snmp is null) throw new InvalidOperationException("Impressora sem SNMP configurado");
        var target = new SnmpTarget(device.Ip, device.Snmp);
        var alerts = new List<string>();
        var anyAnswer = false;
        Exception? lastError = null;

        try
        {
            if (await snmp.GetAsync(target, OidErrorState, ct) is OctetString s)
                alerts.AddRange(PrinterErrors.Decode(s.GetRaw()));
            anyAnswer = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; }

        if (anyAnswer)
        {
            try
            {
                // hrDeviceStatus: 5 = down. Opcional, nem toda impressora informa.
                if (SnmpData.ToInt(await snmp.GetAsync(target, OidDeviceStatus, ct)) == 5 && !alerts.Contains("Offline"))
                    alerts.Add(DeviceFailureAlert);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; }
        }

        IReadOnlyList<SupplyLevel> supplies = [];
        try
        {
            var descr = await snmp.WalkAsync(target, OidSupplyDescr, ct);
            anyAnswer = true;
            if (descr.Count > 0)
            {
                var max = await snmp.WalkAsync(target, OidSupplyMax, ct);
                var level = await snmp.WalkAsync(target, OidSupplyLevel, ct);
                supplies = BuildSupplies(descr, max, level);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; }

        if (!anyAnswer) throw new TimeoutException($"Impressora {device.Ip} não respondeu ao SNMP", lastError);
        return new PrinterState(alerts, supplies);
    }

    /// <summary>Junta as três colunas da tabela de suprimentos pelo índice da linha.</summary>
    public static IReadOnlyList<SupplyLevel> BuildSupplies(
        IReadOnlyList<Variable> descr, IReadOnlyList<Variable> max, IReadOnlyList<Variable> level)
    {
        var maxBy = max.ToDictionary(SnmpData.LastIndex, v => SnmpData.ToInt(v.Data));
        var levelBy = level.ToDictionary(SnmpData.LastIndex, v => SnmpData.ToInt(v.Data));
        return descr
            .OrderBy(SnmpData.LastIndex)
            .Select(d =>
            {
                var i = SnmpData.LastIndex(d);
                var name = SnmpData.ToText(d.Data);
                if (string.IsNullOrWhiteSpace(name)) name = $"Suprimento {i}";
                int? pct = maxBy.TryGetValue(i, out var m) && levelBy.TryGetValue(i, out var l) && m is { } mv && l is { } lv
                    ? ComputePercent(lv, mv) : null;
                return new SupplyLevel(name, pct);
            })
            .ToList();
    }

    /// <summary>
    /// Nível em %. Valores negativos do Printer-MIB (-1 outro, -2 desconhecido, -3 "ainda há algum")
    /// e capacidade máxima não informada resultam em null.
    /// </summary>
    public static int? ComputePercent(int level, int maxCapacity)
    {
        if (level < 0 || maxCapacity <= 0) return null;
        return (int)Math.Clamp(Math.Round(level * 100.0 / maxCapacity), 0, 100);
    }
}

/// <summary>
/// Classificação da impressora (decisão do agente):
/// - Alerta grave (sem papel, atolado, tampa aberta, sem toner, offline, bandejas...) ⇒ Degraded,
///   motivo = todos os alertas separados por ", ".
/// - Algum suprimento abaixo de 10 % ⇒ Degraded (motivo = alertas leves + suprimentos baixos).
/// - Só alertas leves ("Toner baixo", "Papel acabando", manutenção) com suprimentos ≥ 10 % ⇒ continua Up;
///   os alertas vão em Details para aparecer na tela sem pintar de amarelo.
/// </summary>
public static class PrinterClassifier
{
    public const int LowSupplyPercent = 10;

    // Espelha os alertas marcados como "não graves" em NetMap.Shared.PrinterErrors.
    private static readonly HashSet<string> NonSevere = new(StringComparer.Ordinal)
    {
        "Papel acabando", "Toner baixo", "Manutenção solicitada",
        "Bandeja de saída quase cheia", "Manutenção preventiva vencida",
    };

    public static bool IsSevere(string alert) => !NonSevere.Contains(alert);

    public static (bool Degraded, string? Reason) Classify(PrinterState s)
    {
        if (s.Alerts.Any(IsSevere))
            return (true, string.Join(", ", s.Alerts));

        var low = s.Supplies.Where(x => x.Percent is < LowSupplyPercent).ToList();
        if (low.Count > 0)
        {
            var parts = s.Alerts.ToList();
            parts.AddRange(low.Select(x => $"{x.Name} {x.Percent!.Value.ToString(CultureInfo.InvariantCulture)}%"));
            return (true, string.Join(", ", parts));
        }
        return (false, null);
    }
}
