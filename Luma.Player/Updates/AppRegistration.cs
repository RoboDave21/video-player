using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Luma;
/// <summary>
/// Tells Windows that Luma can play videos, for "Open with" and the default apps. It never makes itself the default; only the user can.
/// Everything is below the user's own registry branch and is removed again by uninstalling.
/// </summary>
internal static class AppRegistration
{
    private const string Type = "Luma.Video", ListType = "Luma.Playlist", Capabilities = @"Software\LumaPlayer\Capabilities";
    public static void Register() => Try(() => Register(Registry.CurrentUser, Environment.ProcessPath!));
    public static void Unregister() => Try(() => Unregister(Registry.CurrentUser));
    internal static void Register(RegistryKey root, string exe)
    {
        string open = $"\"{exe}\" \"%1\"", icon = $"\"{exe}\",0";
        foreach (var (type, name) in new[] { (Type, Loc.T("Video", "Video")), (ListType, Loc.T("Playlist", "Playlist")) })
        {
            Set(root, $@"Software\Classes\{type}", null, name);
            Set(root, $@"Software\Classes\{type}\DefaultIcon", null, icon);
            Set(root, $@"Software\Classes\{type}\shell\open\command", null, open);
        }
        // The same entry Windows writes itself when Luma.exe is picked by hand, so an earlier choice follows to the installed version.
        Set(root, @"Software\Classes\Applications\Luma.exe", "FriendlyAppName", "Luma");
        Set(root, @"Software\Classes\Applications\Luma.exe\shell\open\command", null, open);
        Set(root, Capabilities, "ApplicationName", "Luma");
        Set(root, Capabilities, "ApplicationDescription", Loc.T("Video player", "Video-Player"));
        Set(root, Capabilities, "ApplicationIcon", icon);
        foreach (var extension in FolderQueue.Extensions)
        {
            Set(root, @"Software\Classes\Applications\Luma.exe\SupportedTypes", extension, "");
            Set(root, Capabilities + @"\FileAssociations", extension, Type);
            Set(root, $@"Software\Classes\{extension}\OpenWithProgids", Type, "");
        }
        // Playlists only appear under "Open with", not among the default apps.
        foreach (var extension in PlaylistFile.Extensions)
        {
            Set(root, @"Software\Classes\Applications\Luma.exe\SupportedTypes", extension, "");
            Set(root, $@"Software\Classes\{extension}\OpenWithProgids", ListType, "");
        }
        Set(root, @"Software\RegisteredApplications", "Luma", Capabilities);
    }
    internal static void Unregister(RegistryKey root)
    {
        foreach (var type in new[] { Type, ListType }) root.DeleteSubKeyTree($@"Software\Classes\{type}", false);
        root.DeleteSubKeyTree(@"Software\Classes\Applications\Luma.exe", false);
        root.DeleteSubKeyTree(@"Software\LumaPlayer", false);
        using (var apps = root.OpenSubKey(@"Software\RegisteredApplications", true)) apps?.DeleteValue("Luma", false);
        foreach (var extension in FolderQueue.Extensions.Concat(PlaylistFile.Extensions))
            using (var types = root.OpenSubKey($@"Software\Classes\{extension}\OpenWithProgids", true)) foreach (var type in new[] { Type, ListType }) types?.DeleteValue(type, false);
    }
    /// <summary>False for the portable copy, which registers nothing.</summary>
    public static bool Registered { get { using var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications"); return apps?.GetValue("Luma") is not null; } }
    /// <summary>The page of the Windows settings where Luma can be chosen for each video type.</summary>
    public static void OpenDefaults() => Try(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Luma") { UseShellExecute = true }));
    private static void Set(RegistryKey root, string path, string? name, string value) { using var key = root.CreateSubKey(path); key.SetValue(name, value); }
    private static void Try(Action action)
    {
        try { action(); SHChangeNotify(0x08000000, 0, 0, 0); } // SHCNE_ASSOCCHANGED
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException or System.ComponentModel.Win32Exception) { }
    }
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int change, uint flags, nint first, nint second);
}
