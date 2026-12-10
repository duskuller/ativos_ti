using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>"Mudar tipo" de vários equipamentos de uma vez (lista de Equipamentos → selecionar → Mudar tipo).</summary>
public static class DeviceTypeChange
{
    public const int MaxDevices = 1024;

    /// <summary>
    /// Troca o tipo (e sai do grupo da empresa) ou coloca num grupo da empresa (mantém o tipo).
    /// A porta TCP padrão acompanha o tipo, mas uma porta digitada à mão é mantida, e quem só é verificado por porta
    /// nunca fica sem porta. Retorna true se o equipamento era um switch e deixou de ser (quem o usa como switch de
    /// acesso precisa ser desligado dele).
    /// </summary>
    public static bool Apply(Device d, DeviceCategory? category, Guid? groupId)
    {
        if (groupId is { } g)
        {
            d.GroupId = g;
            return false;
        }
        if (category is not { } c) return false;

        var old = d.Category;
        var oldDefault = CategoryInfo.DefaultTcpPort(old);
        var newDefault = CategoryInfo.DefaultTcpPort(c);
        if (d.TcpPort == oldDefault && !(d.Method == CheckMethod.Tcp && newDefault is null)) d.TcpPort = newDefault;
        if (c == DeviceCategory.Notebook && !d.IsLink) d.MayBeOff = true;
        d.Category = c;
        d.GroupId = null;
        return old == DeviceCategory.Switch && c != DeviceCategory.Switch;
    }
}
