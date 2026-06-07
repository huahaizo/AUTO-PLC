using System;
using System.Windows.Forms;

namespace AUTO_PLC
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            OpennessAssemblyResolver.Configure(AutoPlcSettings.Load());
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Form1());
        }
    }
}
