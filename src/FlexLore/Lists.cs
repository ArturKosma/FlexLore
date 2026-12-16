using System.Runtime.InteropServices;

namespace FlexLore;

/// <summary>
/// A ListView that can also show a small image inside a column other than the first, such as the change
/// symbol next to "Deleted". WinForms has no property for that; Windows' own list control has.
/// </summary>
sealed class FlexList : ListView
{
    const int LVM_FIRST = 0x1000;
    const int LVM_SETEXTENDEDLISTVIEWSTYLE = LVM_FIRST + 54;
    const int LVM_SETITEMW = LVM_FIRST + 76;
    const int LVS_EX_SUBITEMIMAGES = 0x2;
    const uint LVIF_IMAGE = 0x2;

    /// <summary>Shows image <paramref name="key"/> of SmallImageList in column <paramref name="column"/> of an item already in the list.</summary>
    public void SetCellImage(ListViewItem item, int column, string key)
    {
        item.SubItems[column].Tag = key; // remembered, to draw again if the window is recreated
        Apply(item.Index, column, key);
    }

    void Apply(int index, int column, string key)
    {
        if (!IsHandleCreated || index < 0 || SmallImageList == null) return;
        var lv = new LVITEM { mask = LVIF_IMAGE, iItem = index, iSubItem = column, iImage = SmallImageList.Images.IndexOfKey(key) };
        SendMessage(Handle, LVM_SETITEMW, IntPtr.Zero, ref lv);
    }

    /// <summary>
    /// Between BeginUpdate and EndUpdate WinForms holds new rows back from Windows, so the images set meanwhile
    /// are applied again once the rows really exist.
    /// </summary>
    public new void EndUpdate()
    {
        base.EndUpdate();
        ApplyAll();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e); // WinForms sets its own styles and puts the items back first
        SendMessage(Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)LVS_EX_SUBITEMIMAGES, (IntPtr)LVS_EX_SUBITEMIMAGES);
        ApplyAll();
    }

    void ApplyAll()
    {
        foreach (ListViewItem item in Items)
            for (int column = 1; column < item.SubItems.Count; column++)
                if (item.SubItems[column].Tag is string key) Apply(item.Index, column, key);
    }

    protected override void WndProc(ref Message m)
    {
        // WinForms rewrites the extended styles now and then (wParam 0 means "all of them");
        // keep the one that draws images in cells.
        if (m.Msg == LVM_SETEXTENDEDLISTVIEWSTYLE)
        {
            long mask = (long)m.WParam;
            if (mask == 0 || (mask & LVS_EX_SUBITEMIMAGES) != 0)
                m.LParam = (IntPtr)((long)m.LParam | LVS_EX_SUBITEMIMAGES);
        }
        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LVITEM
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref LVITEM lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

/// <summary>The small images the lists show: Windows' icon for each file type, and the change symbols.</summary>
static class ListIcons
{
    /// <summary>A new image list holding the change symbols; file-type icons are added as they are needed.</summary>
    public static ImageList Create()
    {
        var list = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = SystemInformation.SmallIconSize };
        foreach (string kind in AppIcon.ChangeKinds) list.Images.Add(ForChange(kind), AppIcon.ChangeSymbol(kind, list.ImageSize.Width));
        return list;
    }

    public static string ForChange(string kind) => "change:" + kind;

    /// <summary>The key of Windows' icon for this kind of file (or a folder), adding it to <paramref name="list"/> the first time.</summary>
    public static string ForFile(ImageList list, string name, bool folder)
    {
        string key = folder ? "<folder>" : Path.GetExtension(name).ToLowerInvariant();
        if (list.Images.ContainsKey(key)) return key;

        // By file type only (no disk access), so it also works for files missing on disk.
        var sfi = new SHFILEINFO();
        SHGetFileInfo(folder ? "folder" : "file" + key, folder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL,
            ref sfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES);
        if (sfi.hIcon != IntPtr.Zero)
        {
            using (var icon = Icon.FromHandle(sfi.hIcon)) list.Images.Add(key, icon.ToBitmap());
            DestroyIcon(sfi.hIcon);
        }
        else
        {
            list.Images.Add(key, new Bitmap(list.ImageSize.Width, list.ImageSize.Height));
        }
        return key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_USEFILEATTRIBUTES = 0x10;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);
}
