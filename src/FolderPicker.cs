using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LegendaTV
{
    // The Explorer-style folder dialog (IFileOpenDialog with FOS_PICKFOLDERS). FolderBrowserDialog in
    // .NET Framework is the old tree view; it is used only if the new dialog cannot be created.
    static class FolderPicker
    {
        const uint NoChangeDir = 0x8, PickFolders = 0x20, ForceFileSystem = 0x40, PathMustExist = 0x800;
        const uint FileSystemPath = 0x80058000; // SIGDN_FILESYSPATH
        const int Cancelled = unchecked((int)0x800704C7); // HRESULT_FROM_WIN32(ERROR_CANCELLED)

        // The chosen folder, or null when the user cancels.
        public static string Show(IWin32Window owner, string title, string initial)
        {
            IFileDialog dialog;
            try
            {
                dialog = (IFileDialog)new FileOpenDialog();
            }
            catch (COMException)
            {
                return ShowClassic(owner, title, initial);
            }
            catch (InvalidCastException)
            {
                return ShowClassic(owner, title, initial);
            }

            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | NoChangeDir | PickFolders | ForceFileSystem | PathMustExist);
                dialog.SetTitle(title);
                IShellItem start;
                if (initial != null && SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out start) == 0)
                {
                    try
                    {
                        dialog.SetFolder(start);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(start);
                    }
                }

                int result = dialog.Show(owner == null ? IntPtr.Zero : owner.Handle);
                if (result == Cancelled) return null;
                if (result != 0) return ShowClassic(owner, title, initial);

                IShellItem item;
                dialog.GetResult(out item);
                try
                {
                    IntPtr name;
                    item.GetDisplayName(FileSystemPath, out name);
                    try
                    {
                        return Marshal.PtrToStringUni(name);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(name);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(dialog);
            }
        }

        static string ShowClassic(IWin32Window owner, string title, string initial)
        {
            using (var dialog = new FolderBrowserDialog { Description = title, ShowNewFolderButton = false })
            {
                if (initial != null) dialog.SelectedPath = initial;
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog
        {
        }

        // IModalWindow and IFileDialog, in vtable order, up to the last method used here.
        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig]
            int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr filters);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint form, out IntPtr name);
        }
    }
}
