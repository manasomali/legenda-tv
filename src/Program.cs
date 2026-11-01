using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LegendaTV
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        // A folder dropped on LegendaTV.exe arrives as the first argument.
        [STAThread]
        static void Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string folder = args.Length > 0 && Directory.Exists(args[0]) ? args[0] : null;
            Application.Run(new MainForm(folder, Theme.FromSystem()));
        }
    }
}
