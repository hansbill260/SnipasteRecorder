using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SnipasteRecorder
{
    // Registry access is isolated from the switch. Tests supply an in-memory store.
    internal sealed class StartupOption
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "SnipasteRecorder";
        readonly string command;
        readonly Func<object> read;
        readonly Action<string> write;

        internal StartupOption(string executable, Func<object> read, Action<string> write)
        {
            command = "\"" + executable + "\" /tray";
            this.read = read;
            this.write = write;
        }

        internal static StartupOption Create(bool testing)
        {
            string path = Application.ExecutablePath;
            if (testing)
            {
                string memory = null;
                return new StartupOption(path, () => memory, value => memory = value);
            }
            return new StartupOption(path, ReadRunValue, WriteRunValue);
        }

        static object ReadRunValue()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key == null ? null : key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        static void WriteRunValue(string value)
        {
            using (RegistryKey key = value == null ? Registry.CurrentUser.OpenSubKey(RunKey, true)
                                                   : Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (value != null) key.SetValue(ValueName, value, RegistryValueKind.String);
                else if (key != null) key.DeleteValue(ValueName, false);
            }
        }

        internal bool Read()
        {
            object current = read();
            if (current == null) return false;
            if (!String.Equals(current as string, command, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("同名启动项指向其他程序或位置，已保留原设置。");
            return true;
        }

        internal void Set(bool enable)
        {
            // Re-read on every user action, including after a long tray session.
            if (Read() == enable) return;
            if (enable && command.Length > 260)
                throw new InvalidOperationException("程序路径过长，请将录屏助手移至更短的路径后重试。");
            write(enable ? command : null);
            if (Read() != enable) throw new InvalidOperationException("Windows 未保存该设置。");
        }
    }

    internal sealed partial class Hub : Form
    {
        const string StartupTitle = "随 Windows 启动";
        const string StartupTip = "当前用户登录 Windows 后在系统托盘启动录屏助手，不会自动录制。";
        StartupOption startup;
        CheckBox startupBox;

        void SetupStartupOption()
        {
            startup = StartupOption.Create(testing);
            startupBox = Switch(StartupTitle, Mark.Startup, 294, SettingsTop + 154, false);
            startupBox.AccessibleDescription = StartupTip;
            // A programmatic refresh of Checked must never write to Windows.
            startupBox.Click += delegate
            {
                bool requested = startupBox.Checked;
                try { startup.Set(requested); }
                catch (Exception error)
                {
                    startupBox.Checked = !requested;
                    RefreshStartupOption();
                    Warning("无法更改登录启动设置。" + error.Message);
                }
            };
            Activated += delegate { RefreshStartupOption(); };
            RefreshStartupOption();
        }

        void RefreshStartupOption()
        {
            try
            {
                startupBox.Checked = startup.Read();
                startupBox.Text = StartupTitle;
                hint.SetToolTip(startupBox, StartupTip);
            }
            catch (Exception error)
            {
                // Don't open a blocking dialog at sign-in. An explicit click can retry.
                startupBox.Text = "启动设置不可用";
                hint.SetToolTip(startupBox, error.Message);
            }
        }
    }
}
