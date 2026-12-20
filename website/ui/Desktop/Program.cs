using System.Globalization;
using System.IO;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        switch (args)
        {
            case ["--wpf"]: WpfDemo.Run(); break;
            case ["--winforms"]: WinFormsDemo.Run(); break;
            case ["--capture", var folder]:
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                Directory.CreateDirectory(folder);
                WpfDemo.Run(Path.Combine(folder, "wpf.png"));
                WinFormsDemo.Run(Path.Combine(folder, "winforms.png"));
                Addresses.Check();
                break;
            default:
                throw new ArgumentException("Use --wpf, --winforms or --capture <directory>.");
        }
    }
}
