using System.IO;
using System.Runtime.InteropServices;

namespace Luma;
/// <summary>What an open Explorer window or tab shows for a folder. Only reads; never changes the window.</summary>
/// <param name="Names">File names in the order they are on screen.</param>
/// <param name="Exact">False when Explorer sorts by a column that Key only approximates.</param>
internal sealed record ExplorerView(IReadOnlyList<string> Names, SortKey Key, bool Descending, bool Exact)
{
    private const int TimeoutMs = 1500;
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public static ExplorerView? Find(string folder)
    {
        // An unresponsive Explorer keeps its query thread and this slot occupied, so hanging threads cannot pile up.
        var started = Environment.TickCount64;
        if (!OneAtATime.Wait(TimeoutMs)) return null;
        var left = (int)Math.Max(1, TimeoutMs - (Environment.TickCount64 - started));
        var result = new TaskCompletionSource<ExplorerView?>();
        var timeout = new CancellationTokenSource(left);
        var thread = new Thread(() =>
        {
            ExplorerView? view = null;
            try { view = Query(folder, timeout.Token); }
            catch { }   // no Explorer order is never an error: the caller falls back to its own sort
            OneAtATime.Release();
            result.SetResult(view);
        }) { IsBackground = true, Name = "Explorer order" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task.Wait(left) ? result.Task.Result : null;
    }
    private sealed record Candidate(IFolderView2 View, string Folder, (int Window, int Tab) Rank);

    private static ExplorerView? Query(string folder, CancellationToken timeout)
    {
        var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!)!;
        var candidates = new List<Candidate>();
        try
        {
            for (int i = 0, count = windows.Count; i < count && !timeout.IsCancellationRequested; i++)
                try { if (Inspect(windows.Item(i)) is { } candidate) candidates.Add(candidate); }
                catch (Exception error) when (error is COMException or InvalidCastException) { }   // closing window, or not a folder view

            var matches = candidates.Where(c => SamePath(c.Folder, folder)).ToList();
            // Mapped drives, junctions and the like. Resolving opens the folder, so only try the ones that can be the same.
            if (matches.Count == 0 && candidates.Where(c => CouldBeSame(c.Folder, folder)).ToList() is { Count: > 0 } possible && Resolve(folder) is { } real)
                matches = possible.Where(c => Resolve(c.Folder) is { } other && SamePath(other, real)).ToList();
            return matches.MinBy(c => c.Rank) is { } best ? Read(best.View, timeout) : null;
        }
        finally
        {
            foreach (var candidate in candidates) Shell.Release(candidate.View);
            Shell.Release(windows);
        }
    }

    private static Candidate? Inspect(object? window)
    {
        object? browser = null, view = null, persist = null;
        nint pidl = 0;
        var keep = false;
        try
        {
            if (window is not IServiceProvider services) return null;
            browser = services.QueryService(new("4C96BE40-915C-11CF-99D3-00AA004AE837"), typeof(IShellBrowser).GUID);
            view = ((IShellBrowser)browser).QueryActiveShellView();
            if (view is not IFolderView2 folderView) return null;
            persist = folderView.GetFolder(typeof(IPersistFolder2).GUID);
            pidl = ((IPersistFolder2)persist).GetCurFolder();
            const uint fileSystemPath = 0x80058000;
            if (SHGetNameFromIDList(pidl, fileSystemPath, out var path) < 0) return null;   // "This PC", search results, ...
            keep = true;
            return new(folderView, path, Rank(((IShellBrowser)browser).GetWindow()));
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
            Shell.Release(persist); if (!keep) Shell.Release(view); Shell.Release(browser); Shell.Release(window);
        }
    }

    private static ExplorerView Read(IFolderView2 view, CancellationToken timeout)
    {
        const uint allItems = 2, inViewOrder = 0x80000000, nameInFolder = 0x80018001;
        var columns = new SortColumn[Math.Max(1, view.GetSortColumnCount())];
        view.GetSortColumns(columns, columns.Length);
        var (key, exact) = Map(columns[0].Key);
        var names = new List<string>();
        var items = (IShellItemArray)view.Items(allItems | inViewOrder, typeof(IShellItemArray).GUID);
        try
        {
            for (int i = 0, count = items.GetCount(); i < count; i++)
            {
                timeout.ThrowIfCancellationRequested();
                var item = items.GetItemAt(i);
                try { names.Add(item.GetDisplayName(nameInFolder)); } finally { Shell.Release(item); }
            }
        }
        finally { Shell.Release(items); }
        return new(names, key, columns[0].Direction < 0, exact);
    }

    private static (SortKey, bool Exact) Map(PropertyKey column) =>
        column == PropertyKey.Name || column == PropertyKey.FileName ? (SortKey.Name, true) :
        column == PropertyKey.Modified ? (SortKey.DateModified, true) :
        column == PropertyKey.Created ? (SortKey.DateCreated, true) :
        column == PropertyKey.Size ? (SortKey.Size, true) :
        column == PropertyKey.TypeText || column == PropertyKey.FileType ? (SortKey.Type, true) :
        column == PropertyKey.Duration ? (SortKey.Duration, true) :
        column == PropertyKey.ItemDate ? (SortKey.DateModified, false) : (SortKey.Name, false);

    // Windows keeps top-level windows, and Explorer its tabs, in "last used first" z-order.
    private static (int, int) Rank(nint tab)
    {
        var window = GetAncestor(tab, 2);
        return (Position(window), window == tab ? 0 : Position(tab));
        static int Position(nint handle) { var n = 0; while (n < 10_000 && (handle = GetWindow(handle, 3)) != 0) n++; return n; }
    }

    private static string Trim(string path) => path.TrimEnd('\\', '/');
    private static bool SamePath(string a, string b) => string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);
    private static bool CouldBeSame(string a, string b)
    {
        string x = Path.GetFileName(Trim(a)), y = Path.GetFileName(Trim(b));
        return string.Equals(x, y, StringComparison.OrdinalIgnoreCase) || IsRoot(a) || IsRoot(b) || IsLink(a) || IsLink(b);
        static bool IsRoot(string path) => Path.GetDirectoryName(path) is null;
        static bool IsLink(string path) => !path.StartsWith(@"\\") && Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }
    private static string? Resolve(string folder)
    {
        const int shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        using var handle = CreateFileW(folder, 0, shareAll, 0, openExisting, backupSemantics, 0);
        if (handle.IsInvalid) return null;
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, buffer.Length, 0);
        return length > 0 && length < buffer.Length ? new(buffer, 0, length) : null;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SortColumn { public PropertyKey Key; public int Direction; }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object? Item([MarshalAs(UnmanagedType.Struct)] object index);
    }
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider { [return: MarshalAs(UnmanagedType.IUnknown)] object QueryService(in Guid service, in Guid iid); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        nint GetWindow();
        void ContextSensitiveHelp(); void InsertMenus(); void SetMenu(); void RemoveMenus(); void SetStatusText(); void EnableModeless();
        void TranslateAccelerator(); void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
        [return: MarshalAs(UnmanagedType.IUnknown)] object QueryActiveShellView();
    }
    [ComImport, Guid("1AC3D9F0-175C-11D1-95BE-00609797EA4F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFolder2 { void GetClassID(); void Initialize(); nint GetCurFolder(); }
    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView2
    {
        void GetCurrentViewMode(); void SetCurrentViewMode();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetFolder(in Guid iid);
        void Item(); void ItemCount();
        [return: MarshalAs(UnmanagedType.IUnknown)] object Items(uint flags, in Guid iid);
        void GetSelectionMarkedItem(); void GetFocusedItem(); void GetItemPosition(); void GetSpacing(); void GetDefaultSpacing();
        void GetAutoArrange(); void SelectItem(); void SelectAndPositionItems();
        void SetGroupBy(); void GetGroupBy(); void SetViewProperty(); void GetViewProperty(); void SetTileViewProperties();
        void SetExtendedTileViewProperties(); void SetText(); void SetCurrentFolderFlags(); void GetCurrentFolderFlags();
        int GetSortColumnCount(); void SetSortColumns();
        void GetSortColumns([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] SortColumn[] columns, int count);
    }
    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(); void GetPropertyStore(); void GetPropertyDescriptionList(); void GetAttributes();
        int GetCount(); IShellItem GetItemAt(int index);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetNameFromIDList(nint pidl, uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path, uint access, int share, nint security, int disposition, int flags, nint template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle file, [Out] char[] path, int length, int flags);
}