namespace NetMap.Shared;

/// <summary>Contas com intervalos de tempo (quedas, pausas). Regras puras, usadas no relatório de SLA e no histórico.</summary>
public static class Intervals
{
    /// <summary>Une intervalos sobrepostos, ordenados.</summary>
    public static List<Interval> Merge(IEnumerable<Interval> items)
    {
        var result = new List<Interval>();
        foreach (var i in items.Where(i => i.End > i.Start).OrderBy(i => i.Start))
        {
            if (result.Count > 0 && i.Start <= result[^1].End)
            {
                if (i.End > result[^1].End) result[^1] = result[^1] with { End = i.End };
            }
            else result.Add(i);
        }
        return result;
    }

    /// <summary>Interseção de duas listas já unidas (ordenadas, sem sobreposição).</summary>
    public static List<Interval> Intersect(List<Interval> a, List<Interval> b)
    {
        var result = new List<Interval>();
        foreach (var x in a)
            foreach (var y in b)
            {
                var s = x.Start > y.Start ? x.Start : y.Start;
                var e = x.End < y.End ? x.End : y.End;
                if (e > s) result.Add(new Interval(s, e));
            }
        return Merge(result);
    }

    /// <summary>Tempo de uma lista unida que cai dentro de [start, end).</summary>
    public static TimeSpan Overlap(DateTimeOffset start, DateTimeOffset end, List<Interval> merged)
    {
        var total = TimeSpan.Zero;
        foreach (var i in merged)
        {
            var s = i.Start > start ? i.Start : start;
            var e = i.End < end ? i.End : end;
            if (e > s) total += e - s;
        }
        return total;
    }

    /// <summary>
    /// Início da medição de um link: o maior entre o início do período e o dia em que ele virou link
    /// (<paramref name="linkSince"/> null = link desde sempre).
    /// </summary>
    public static DateTimeOffset LinkStart(DateTimeOffset periodStart, DateTimeOffset? linkSince) =>
        linkSince is { } s && s > periodStart ? s : periodStart;

    /// <summary>
    /// Quando a filial ficou fora: TODOS os links fora ao mesmo tempo (interseção). Um link ainda não existia antes do
    /// seu início (<see cref="LinkStart"/>) e por isso não segura a filial nesse tempo (conta como fora a partir de
    /// <paramref name="siteStart"/>, o início do link mais antigo). Sem links: lista vazia.
    /// </summary>
    public static List<Interval> SiteDown(IReadOnlyList<(List<Interval> Down, DateTimeOffset Start)> links, DateTimeOffset siteStart)
    {
        if (links.Count == 0) return [];
        List<Interval> Of((List<Interval> Down, DateTimeOffset Start) l) =>
            l.Start > siteStart ? Merge(l.Down.Append(new Interval(siteStart, l.Start))) : l.Down;
        return links.Skip(1).Aggregate(Of(links[0]), (acc, l) => Intersect(acc, Of(l)));
    }
}
