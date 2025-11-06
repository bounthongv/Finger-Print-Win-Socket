using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FingerBridgeApp
{
    static class Program
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AllocConsole();

        [STAThread]
        static void Main(string[] args)
        {
            AllocConsole();
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Check for a command-line argument to run in headless mode
            bool headless = args.Contains("--headless");

            var mainForm = new FingerprintGuiApp(headless);
            mainForm.InitializeAppAsync().Wait();

            if (headless)
            {
                Console.WriteLine("Application running in headless mode (API only).");
                Console.WriteLine("Press Ctrl+C to exit.");
                // Keep the application alive so the background servers can run
                new AutoResetEvent(false).WaitOne();
            }
            else
            {
                try
                {
                    // Run the application with the GUI
                    Application.Run(mainForm);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"🔥🔥🔥 An unhandled exception occurred: {ex.ToString()}");
                }
                finally
                {
                    Console.WriteLine("\nPress Enter to exit...");
                    Console.ReadLine();
                }
            }
        }
    }
}
