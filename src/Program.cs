using System;
using System.Threading;
using System.Windows.Forms;

namespace CompanionStrip
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (new Mutex(true, "CompanionStrip.SingleInstance", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new StripForm(Config.Load()));
            }
        }
    }
}
