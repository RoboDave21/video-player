using System.IO;
using System.Runtime.InteropServices;

namespace Luma;
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct PropertyKey(Guid Format, int Id)
{
    private static readonly Guid Storage = new("B725F130-47EF-101A-A5F1-02608C9EEBAC");
    public static readonly PropertyKey TypeText = new(Storage, 4), Name = new(Storage, 10), Size = new(Storage, 12),
        Modified = new(Storage, 14), Created = new(Storage, 15),
        FileName = new(new("41CF5AE0-F75A-4806-BD87-59C7D9248EB9"), 100),
        FileType = new(new("28636AA6-953D-11D2-B5D6-00C04FD918D0"), 11),
        ItemDate = new(new("F7DB74B4-4287-4103-AFBA-F1B13DCD75CF"), 100),
        Duration = new(new("64440490-4C8B-11D1-8B70-080036B11A03"), 3);
}

[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    void BindToHandler(); void GetParent();
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetDisplayName(uint form);
}
[ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem2
{
    void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
    void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys(); void GetPropertyDescriptionList();
    void Update(); void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32(); void GetString(); void GetUInt32();
    [PreserveSig] int GetUInt64(in PropertyKey key, out ulong value);
}
[ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(long size, int flags, out nint bitmap);   // SIZE is two 32-bit values passed as one 64-bit register
}

internal static class Shell
{
    /// <summary>Opens a file as a shell item with the wanted interface, or null.</summary>
    public static T? Item<T>(string path) where T : class =>
        SHCreateItemFromParsingName(path, 0, typeof(T).GUID, out var item) >= 0 ? (T)item! : null;
    public static void Release(object? com) { if (com is not null) Marshal.ReleaseComObject(com); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
}

/// <summary>Explorer's text for a file type ("MP4 Video File"), which is what its Type column sorts by.</summary>
internal static class FileTypes
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase);
    public static string Describe(string path) => Known.GetOrAdd(Path.GetExtension(path), extension =>
    {
        const int normalFile = 0x80, typeName = 0x400, byExtensionOnly = 0x10;
        var info = new FileInfoW();
        return SHGetFileInfoW("x" + extension, normalFile, ref info, Marshal.SizeOf<FileInfoW>(), typeName | byExtensionOnly) != 0 && info.Type.Length > 0
            ? info.Type : extension;
    });

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoW
    {
        public nint Icon; public int IconIndex; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfoW(string path, int attributes, ref FileInfoW info, int size, int flags);
}