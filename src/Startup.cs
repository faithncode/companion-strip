using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CompanionStrip
{
    /// <summary>Start with Windows, through the current user's Run key (no admin rights).</summary>
    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CompanionStrip";

        /// <summary>
        /// Called on every launch, so a moved or replaced exe updates its entry.
        /// Returns false if Windows refused the change.
        /// </summary>
        public static bool Apply(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled) key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue(ValueName, false);
                }
                return true;
            }
            catch (Exception)
            {
                // A locked-down PC must not stop the strip from running.
                return false;
            }
        }
    }
}
