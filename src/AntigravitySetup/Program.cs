using System;
using System.Threading;
using System.Windows.Forms;

namespace AntigravitySetup
{
    internal static class Program
    {
        private const string MutexName = "Local\\AntigravitySuite.Setup.SingleInstance";

        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew = false;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "Antigravity Suite 安装向导已经在运行。",
                        "Antigravity Suite",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string prefill = ParseDirectoryArgument(args);

                try
                {
                    Application.Run(new SetupForm(prefill));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "安装向导发生错误：" + Environment.NewLine + ex.Message,
                        "Antigravity Suite",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    GC.KeepAlive(mutex);
                }
            }
        }

        /// <summary>Supports /D=&lt;dir&gt;, --dir &lt;dir&gt; and --dir=&lt;dir&gt;.</summary>
        private static string ParseDirectoryArgument(string[] args)
        {
            if (args == null) return "";

            for (int i = 0; i < args.Length; i++)
            {
                string argument = args[i] == null ? "" : args[i].Trim();

                const string shortPrefix = "/D=";
                if (argument.StartsWith(shortPrefix, StringComparison.OrdinalIgnoreCase))
                    return TrimQuotes(argument.Substring(shortPrefix.Length));

                const string longPrefix = "--dir=";
                if (argument.StartsWith(longPrefix, StringComparison.OrdinalIgnoreCase))
                    return TrimQuotes(argument.Substring(longPrefix.Length));

                if (string.Equals(argument, "--dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    return TrimQuotes(args[i + 1]);
            }

            return "";
        }

        private static string TrimQuotes(string value)
        {
            if (value == null) return "";
            return value.Trim().Trim('"').Trim();
        }
    }
}
