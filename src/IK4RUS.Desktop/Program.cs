using System.Windows;
using IK4RUS.Desktop.Core.QuickPreview;

namespace IK4RUS.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Isolated headless local PDF renderer subprocess: runs strictly BEFORE WPF / wpfgfx_cor3.dll
        // is initialized so Windows.Data.Pdf.dll COM teardown is 100% leak-free, crash-isolated, and exits 0.
        if (PdfWorkerHost.IsWorkerCommandLine(args))
        {
            return PdfWorkerHost.RunWorkerLoop();
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
