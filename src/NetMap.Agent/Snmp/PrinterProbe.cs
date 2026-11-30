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

/// <summary>
/// Lê a impressora por SNMP (HOST-RESOURCES-MIB + Printer-MIB, RFC 2790/3805).
/// <para>
/// O índice da impressora (hrDeviceIndex) costuma ser 1, mas não sempre (Ricoh, Kyocera, Xerox e
/// servidores de impressão usam outros): se ".1" não existe, o agente procura a primeira linha da tabela.
/// </para>
/// <para>
/// hrPrinterDetectedErrorState é um OCTET STRING de bits (1 ou 2 bytes; bit 0 = 0x80 do 1º byte).
/// Alguns firmwares devolvem INTEGER; também é aceito.
/// </para>
/// </summary>
public sealed class PrinterProbe(ISnmpClient snmp) : IPrinterProbe
{
    public const string OidErrorStateColumn = "1.3.6.1.2.1.25.3.5.1.2"; // hrPrinterDetectedErrorState
    public const string OidErrorState = OidErrorStateColumn + ".1";      // ... da impressora hrDeviceIndex 1
    public const string OidDeviceStatusColumn = "1.3.6.1.2.1.25.3.2.1.5"; // hrDeviceStatus
    public const string OidDeviceStatus = OidDeviceStatusColumn + ".1";
    // Colunas da tabela de suprimentos; linhas = coluna.hrDeviceIndex.prtMarkerSuppliesIndex
    public const string OidSupplyDescr = "1.3.6.1.2.1.43.11.1.1.6";   // prtMarkerSuppliesDescription
    public const string OidSupplyMax = "1.3.6.1.2.1.43.11.1.1.8";     // prtMarkerSuppliesMaxCapacity
    public const string OidSupplyLevel = "1.3.6.1.2.1.43.11.1.1.9";   // prtMarkerSuppliesLevel

    public const string DeviceFailureAlert = "Impressora em falha";

    public async Task<PrinterState> ProbeAsync(AgentDevice device, CancellationToken ct)
    {
        if (device.Snmp is null) throw new InvalidOperationException("Impressora sem SNMP configurado");
        var target = new SnmpTarget(device.Ip, device.Snmp);
        var alerts = new List<string>();
        var anyAnswer = false;
        Exception? lastError = null;
        var hrIndex = 1;

        try
        {
            var state = await snmp.GetAsync(target, OidErrorState, ct);
            anyAnswer = true;
            if (state is null)
            {
                // Impressora com outro hrDeviceIndex: pega a primeira linha da coluna.
                var rows = await snmp.WalkAsync(target, OidErrorStateColumn, ct);
                if (rows.Count > 0)
                {
                    hrIndex = SnmpData.LastIndex(rows[0]);
                    state = rows[0].Data;
                }
            }
            alerts.AddRange(PrinterErrors.Decode(ErrorStateBytes(state)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; }

        if (anyAnswer)
        {
            try
            {
                // hrDeviceStatus: 5 = down. Opcional, nem toda impressora informa.
                if (SnmpData.ToInt(await snmp.GetAsync(target, $"{OidDeviceStatusColumn}.{hrIndex}", ct)) == 5 && !alerts.Contains("Offline"))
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

    /// <summary>Bytes de hrPrinterDetectedErrorState: OCTET STRING (normal) ou INTEGER (alguns firmwares).</summary>
    public static byte[] ErrorStateBytes(Lextm.SharpSnmpLib.ISnmpData? d) => d switch
    {
        OctetString s => s.GetRaw(),
        Integer32 i when i.ToInt32() is >= 0 and <= 0xFF => [(byte)i.ToInt32()],
        Integer32 i when i.ToInt32() is > 0xFF and <= 0xFFFF => [(byte)(i.ToInt32() >> 8), (byte)(i.ToInt32() & 0xFF)],
        _ => [],
    };

    /// <summary>Chave da linha: os dois últimos números do OID (hrDeviceIndex.prtMarkerSuppliesIndex).</summary>
    private static (uint, uint) RowKey(Variable v)
    {
        var n = v.Id.ToNumerical();
        return n.Length >= 2 ? (n[^2], n[^1]) : (0, n[^1]);
    }

    /// <summary>Junta as três colunas da tabela de suprimentos pelo índice da linha.</summary>
    public static IReadOnlyList<SupplyLevel> BuildSupplies(
        IReadOnlyList<Variable> descr, IReadOnlyList<Variable> max, IReadOnlyList<Variable> level)
    {
        var maxBy = max.GroupBy(RowKey).ToDictionary(g => g.Key, g => SnmpData.ToInt(g.First().Data));
        var levelBy = level.GroupBy(RowKey).ToDictionary(g => g.Key, g => SnmpData.ToInt(g.First().Data));
        return descr
            .OrderBy(RowKey)
            .Select(d =>
            {
                var k = RowKey(d);
                var name = SnmpData.ToText(d.Data);
                if (string.IsNullOrWhiteSpace(name)) name = $"Suprimento {k.Item2}";
                int? pct = maxBy.TryGetValue(k, out var m) && levelBy.TryGetValue(k, out var l) && m is { } mv && l is { } lv
                    ? ComputePercent(lv, mv) : null;
                return new SupplyLevel(name, pct);
            })
            .ToList();
    }

    /// <summary>
    /// Nível em %. Valores negativos do Printer-MIB (-1 outro, -2 desconhecido, -3 "ainda há algum")
    /// e capacidade máxima não informada (-1/-2/0) resultam em null (= "sem dado", nunca "0 %").
    /// Nível acima do máximo (firmware com bug) fica 100 %.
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

    /// <summary>A classificação grave/não grave fica em NetMap.Shared.PrinterErrors.</summary>
    public static bool IsSevere(string alert) => PrinterErrors.IsSevere(alert);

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
