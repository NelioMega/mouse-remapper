using MouseRemapper.UI;

namespace MouseRemapper;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Deux instances = deux hooks qui se marchent dessus. On n'en veut qu'une.
        using var single = new Mutex(true, @"Local\MouseRemapper.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("Mouse Remapper tourne déjà (regarde dans la zone de notification).",
                "Mouse Remapper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
