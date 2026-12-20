using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace NativeLichess.Lichess.Files;

/// <summary>Who opens .pgn files on this PC, as far as this app is concerned.</summary>
public enum PgnAssociationState
{
    /// <summary>Nothing opens .pgn files.</summary>
    None,

    /// <summary>NativeLichess opens them.</summary>
    Ours,

    /// <summary>Another app opens them (<see cref="PgnAssociation.OwnerName"/> says which).</summary>
    Other,

    /// <summary>NativeLichess is registered, but Windows keeps the user's earlier choice of another app.</summary>
    UserChoiceElsewhere,
}

/// <summary>
/// Opens .pgn files with NativeLichess, for the current user only (HKCU\Software\Classes, no admin rights):
/// a ProgID whose open command passes the file as "%1", the .pgn extension pointing at it, and an
/// "Open with" entry. Nothing is written until <see cref="Register"/> is called, which the app only does
/// when the user agrees.
/// </summary>
/// <param name="exePath">The app to open files with.</param>
/// <param name="root">The registry root under HKCU ("Software"); tests use a key of their own.</param>
/// <param name="notifyShell">Tell Explorer that associations changed (off in tests).</param>
[SupportedOSPlatform("windows")]
public sealed class PgnAssociation(string exePath, string root = "Software", bool notifyShell = true)
{
    public const string ProgId = "NativeLichess.pgn";
    public const string Extension = ".pgn";

    private string Classes => root + @"\Classes";
    private string UserChoiceKey => root + @"\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + Extension + @"\UserChoice";
    private bool IsRealRoot => root == "Software";

    /// <summary>The open command: the app, then the file.</summary>
    public string Command => $"\"{exePath}\" \"%1\"";

    public PgnAssociationState State
    {
        get
        {
            string? choice = UserChoice();
            string? current = CurrentProgId();
            if (choice is not null && !string.Equals(choice, ProgId, StringComparison.OrdinalIgnoreCase))
                return string.Equals(current, ProgId, StringComparison.OrdinalIgnoreCase) && IsProgIdRegistered()
                    ? PgnAssociationState.UserChoiceElsewhere
                    : PgnAssociationState.Other;
            if (string.Equals(choice ?? current, ProgId, StringComparison.OrdinalIgnoreCase))
                return IsProgIdRegistered() ? PgnAssociationState.Ours : PgnAssociationState.None;
            return current is null ? PgnAssociationState.None : PgnAssociationState.Other;
        }
    }

    /// <summary>A name for the app that opens .pgn files now, if it isn't this one.</summary>
    public string? OwnerName
    {
        get
        {
            string? progId = UserChoice() ?? CurrentProgId();
            if (progId is null || string.Equals(progId, ProgId, StringComparison.OrdinalIgnoreCase)) return null;
            if (progId.StartsWith(@"Applications\", StringComparison.OrdinalIgnoreCase))
                return Path.GetFileNameWithoutExtension(progId[@"Applications\".Length..]);
            string? described = ReadDefault(Classes + @"\" + progId) ?? (IsRealRoot ? ReadMachineDefault(progId) : null);
            return string.IsNullOrWhiteSpace(described) ? progId : described;
        }
    }

    /// <summary>Opens .pgn files with this app (for the current user).</summary>
    public void Register()
    {
        using (var prog = Registry.CurrentUser.CreateSubKey(Classes + @"\" + ProgId))
        {
            prog.SetValue("", "PGN chess game");
            using var icon = prog.CreateSubKey("DefaultIcon");
            icon.SetValue("", $"\"{exePath}\",0");
            using var command = prog.CreateSubKey(@"shell\open\command");
            command.SetValue("", Command);
        }
        using (var ext = Registry.CurrentUser.CreateSubKey(Classes + @"\" + Extension))
        {
            ext.SetValue("", ProgId);
            using var openWith = ext.CreateSubKey("OpenWithProgids");
            openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        Notify();
    }

    /// <summary>Removes this app's registration (and the .pgn link, if it still points here).</summary>
    public void Unregister()
    {
        using (var ext = Registry.CurrentUser.OpenSubKey(Classes + @"\" + Extension, writable: true))
        {
            if (ext is not null)
            {
                if (string.Equals(ext.GetValue("") as string, ProgId, StringComparison.OrdinalIgnoreCase)) ext.DeleteValue("", throwOnMissingValue: false);
                using var openWith = ext.OpenSubKey("OpenWithProgids", writable: true);
                openWith?.DeleteValue(ProgId, throwOnMissingValue: false);
            }
        }
        Registry.CurrentUser.DeleteSubKeyTree(Classes + @"\" + ProgId, throwOnMissingSubKey: false);
        Notify();
    }

    /// <summary>
    /// If the app was registered from another folder (the zip unpacked somewhere new), points the open
    /// command at this copy. Only touches this app's own ProgID. Returns true if it changed anything.
    /// </summary>
    public bool UpdatePath()
    {
        using var command = Registry.CurrentUser.OpenSubKey(Classes + @"\" + ProgId + @"\shell\open\command", writable: true);
        if (command is null || command.GetValue("") as string == Command) return false;
        command.SetValue("", Command);
        using var icon = Registry.CurrentUser.OpenSubKey(Classes + @"\" + ProgId + @"\DefaultIcon", writable: true);
        icon?.SetValue("", $"\"{exePath}\",0");
        Notify();
        return true;
    }

    private bool IsProgIdRegistered() =>
        ReadDefault(Classes + @"\" + ProgId + @"\shell\open\command") is string command && command.Length > 0;

    /// <summary>The ProgID .pgn points at: the user's own classes first, then the machine's.</summary>
    private string? CurrentProgId() =>
        ReadDefault(Classes + @"\" + Extension) ?? (IsRealRoot ? ReadMachineDefault(Extension) : null);

    /// <summary>The app picked in "Open with → Always", which wins over the classes.</summary>
    private string? UserChoice()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UserChoiceKey);
        return key?.GetValue("ProgId") as string is { Length: > 0 } id ? id : null;
    }

    private static string? ReadDefault(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue("") as string is { Length: > 0 } value ? value : null;
    }

    private static string? ReadMachineDefault(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"Software\Classes\" + path);
        return key?.GetValue("") as string is { Length: > 0 } value ? value : null;
    }

    private void Notify()
    {
        if (notifyShell) SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
