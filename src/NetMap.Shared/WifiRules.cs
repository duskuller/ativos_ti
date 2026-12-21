namespace NetMap.Shared;

/// <summary>Lotação de uma antena Wi-Fi: normal (verde), movimentada (laranja) ou cheia (vermelho).</summary>
public enum WifiLevel { Normal, Busy, Full }

/// <summary>Uma posição (deviceId, x, y) de antena na planta; x/y de 0 a 1 (fração da largura/altura da imagem).</summary>
public sealed record WifiPlacement(Guid DeviceId, double? X, double? Y);

/// <summary>Média de aparelhos por dia da semana × hora (0 = domingo) e o horário de pico.</summary>
public sealed record WifiPeakHours(double?[][] Average, int[][] Max, int? PeakWeekday, int? PeakHour, double? PeakAverage,
    double?[] HourAverage, int Samples);

/// <summary>
/// Regras das antenas (ExtremeCloud IQ): faixas de lotação, validação de limites e da planta, e o horário de pico.
/// Valores padrão do leiaute aprovado: verde até 20 aparelhos, laranja de 21 a 40, vermelho acima de 40.
/// </summary>
public static class WifiRules
{
    public const int DefaultWarnAbove = 20;
    public const int DefaultFullAbove = 40;
    public const int MaxThreshold = 1000;
    /// <summary>Leitura dos aparelhos conectados no ExtremeCloud IQ.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    /// <summary>Leitura mais velha que isto não aparece (a nuvem parou de responder).</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan BucketSize = TimeSpan.FromMinutes(5);
    public const int RetentionDays = 90;
    public const int MaxPlanBytes = 10 * 1024 * 1024;
    public const int MaxPlanSide = 10000;
    public const int MaxPlansPerSite = 20;
    public const int MaxPlanNameLength = 60;

    public static (int Warn, int Full) Thresholds(int? warnAbove, int? fullAbove)
    {
        var warn = warnAbove is > 0 ? warnAbove.Value : DefaultWarnAbove;
        var full = fullAbove is > 0 ? fullAbove.Value : DefaultFullAbove;
        return full > warn ? (warn, full) : (DefaultWarnAbove, DefaultFullAbove);
    }

    public static WifiLevel Level(int clients, int? warnAbove = null, int? fullAbove = null)
    {
        var (warn, full) = Thresholds(warnAbove, fullAbove);
        return clients > full ? WifiLevel.Full : clients > warn ? WifiLevel.Busy : WifiLevel.Normal;
    }

    /// <summary>Limites da antena (null = padrão). Devolve a mensagem de erro, ou null se estiver certo.</summary>
    public static string? ValidateThresholds(int? warnAbove, int? fullAbove)
    {
        if (warnAbove is null && fullAbove is null) return null;
        if (warnAbove is null || fullAbove is null) return "Wi-Fi: informe os dois limites (laranja e vermelho) ou deixe os dois vazios.";
        if (warnAbove < 1 || fullAbove > MaxThreshold) return $"Wi-Fi: use limites entre 1 e {MaxThreshold} aparelhos.";
        if (fullAbove <= warnAbove) return "Wi-Fi: o limite do vermelho precisa ser maior que o do laranja.";
        return null;
    }

    /// <summary>Posição na planta: os dois valores entre 0 e 1, ou os dois vazios (tira a antena da planta).</summary>
    public static bool ValidPosition(double? x, double? y) =>
        (x is null && y is null) ||
        (x is { } a && y is { } b && double.IsFinite(a) && double.IsFinite(b) && a is >= 0 and <= 1 && b is >= 0 and <= 1);

    /// <summary>Tipo da imagem da planta pelos primeiros bytes (PNG, JPEG ou WebP). PDF é convertido em imagem na tela.</summary>
    public static string? ImageType(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            return "image/webp";
        return null;
    }

    /// <summary>Largura × altura da imagem (PNG/JPEG/WebP), lida do cabeçalho. Null se não conseguir.</summary>
    public static (int Width, int Height)? ImageSize(ReadOnlySpan<byte> b)
    {
        switch (ImageType(b))
        {
            case "image/png" when b.Length >= 24:
                return (BigEndian(b[16..20]), BigEndian(b[20..24]));
            case "image/jpeg":
                for (var i = 2; i + 9 < b.Length;)
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    var marker = b[i + 1];
                    if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) { i += 2; continue; }
                    var len = (b[i + 2] << 8) | b[i + 3];
                    // SOF0..SOF15, menos DHT (C4), JPG (C8) e DAC (CC).
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                        return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                    if (len < 2) return null;
                    i += 2 + len;
                }
                return null;
            case "image/webp" when b.Length >= 30:
                var chunk = System.Text.Encoding.ASCII.GetString(b[12..16]);
                if (chunk == "VP8X") return (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16));
                if (chunk == "VP8L") return (1 + ((b[21] | b[22] << 8) & 0x3FFF), 1 + ((b[22] >> 6 | b[23] << 2 | b[24] << 10) & 0x3FFF));
                if (chunk == "VP8 ") return ((b[26] | b[27] << 8) & 0x3FFF, (b[28] | b[29] << 8) & 0x3FFF);
                return null;
            default:
                return null;
        }
    }

    private static int BigEndian(ReadOnlySpan<byte> s) => (s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3];

    /// <summary>Nome do equipamento para comparar com o ExtremeCloud IQ: minúsculo, sem domínio, sem espaços.</summary>
    public static string MatchKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var s = name.Trim().ToLowerInvariant();
        var dot = s.IndexOf('.');
        if (dot > 0 && !System.Net.IPAddress.TryParse(s, out _)) s = s[..dot];
        return new string(s.Where(char.IsLetterOrDigit).ToArray());
    }

    public static DateTimeOffset BucketOf(DateTimeOffset at)
    {
        var u = at.ToUniversalTime();
        return new DateTimeOffset(u.UtcTicks - u.UtcTicks % BucketSize.Ticks, TimeSpan.Zero);
    }

    /// <summary>
    /// Horário de pico: <paramref name="totals"/> = total de aparelhos em cada bloco de 5 min (soma das antenas).
    /// Faz a média por dia da semana × hora no fuso da empresa e acha a célula com a maior média.
    /// </summary>
    public static WifiPeakHours PeakHours(IEnumerable<(DateTimeOffset At, double Clients)> totals, TimeZoneInfo tz)
    {
        var sum = new double[7, 24];
        var count = new int[7, 24];
        var max = new int[7][];
        for (var d = 0; d < 7; d++) max[d] = new int[24];
        var hourSum = new double[24];
        var hourCount = new int[24];
        var n = 0;
        foreach (var (at, clients) in totals)
        {
            var local = TimeZoneInfo.ConvertTime(at, tz);
            var d = (int)local.DayOfWeek;
            var h = local.Hour;
            sum[d, h] += clients;
            count[d, h]++;
            max[d][h] = Math.Max(max[d][h], (int)Math.Round(clients));
            hourSum[h] += clients;
            hourCount[h]++;
            n++;
        }
        var avg = new double?[7][];
        int? pw = null, ph = null;
        double? pa = null;
        for (var d = 0; d < 7; d++)
        {
            avg[d] = new double?[24];
            for (var h = 0; h < 24; h++)
            {
                if (count[d, h] == 0) continue;
                var a = Math.Round(sum[d, h] / count[d, h], 1);
                avg[d][h] = a;
                if (pa is null || a > pa) { pa = a; pw = d; ph = h; }
            }
        }
        var hourAvg = Enumerable.Range(0, 24).Select(h => hourCount[h] == 0 ? (double?)null : Math.Round(hourSum[h] / hourCount[h], 1)).ToArray();
        return new WifiPeakHours(avg, max, pw, ph, pa, hourAvg, n);
    }
}
