using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace LegendaTV
{
    // The options as the user last left them, in HKCU\Software\LegendaTV, one DWORD (0 or 1) each.
    // Reading or writing never fails: without the key, or without access to it, the defaults stay.
    static class Settings
    {
        const string KeyPath = @"Software\LegendaTV";

        public static bool Get(string name, bool fallback)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    object value = key == null ? null : key.GetValue(name);
                    return value is int ? (int)value != 0 : fallback;
                }
            }
            catch (SecurityException) { return fallback; }
            catch (UnauthorizedAccessException) { return fallback; }
            catch (IOException) { return fallback; }
        }

        public static void Set(string name, bool value)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (key != null) key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch (SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
    }
}
