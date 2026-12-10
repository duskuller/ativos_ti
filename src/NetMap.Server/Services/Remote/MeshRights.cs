namespace NetMap.Server.Services;

/// <summary>Direitos de grupo e bits de consentimento do MeshCentral (meshuser.js / meshcentral.js, v1.3.2).</summary>
public static class MeshRights
{
    public const long EditMesh = 0x1, ManageUsers = 0x2, ManageComputers = 0x4, RemoteControl = 0x8, AgentConsole = 0x10,
        ServerFiles = 0x20, WakeDevice = 0x40, SetNotes = 0x80, RemoteViewOnly = 0x100, NoTerminal = 0x200, NoFiles = 0x400,
        NoAmt = 0x800, Uninstall = 0x8000, RemoteCommand = 0x20000, ResetOff = 0x40000, GuestSharing = 0x80000,
        DeviceDetails = 0x100000, Relay = 0x200000, NoRegistry = 0x400000, NoSoftware = 0x800000;

    public const int ConsentDesktopNotify = 1, ConsentDesktopPrompt = 8, ConsentPrivacyBar = 64;

    /// <summary>Técnico: só tela remota (sem terminal, AMT, registro, programas; arquivos conforme a regra).</summary>
    public static long ForTechnician(bool allowFiles) =>
        RemoteControl | NoTerminal | NoAmt | NoRegistry | NoSoftware | (allowFiles ? 0 : NoFiles);

    /// <summary>Consentimento do grupo: faixa vermelha sempre; aviso Permitir/Recusar se a regra pedir.</summary>
    public static int ConsentFlags(bool promptUser) =>
        ConsentDesktopNotify | ConsentPrivacyBar | (promptUser ? ConsentDesktopPrompt : 0);
}
