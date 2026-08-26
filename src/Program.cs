using System.Diagnostics;
using MouseRemapper.Native;
using MouseRemapper.UI;

namespace MouseRemapper;

internal static class Program
{
    private const string MutexName = @"Local\MouseRemapper.SingleInstance";

    [STAThread]
    private static void Main()
    {
        // Deux instances = deux hooks qui se marchent dessus. On n'en veut qu'une.
        using var single = new Mutex(initiallyOwned: true, MutexName, out var isFirst);
        if (!isFirst)
        {
            HandOffToExistingInstance();
            return;
        }

        ApplicationConfiguration.Initialize();

        // Un plantage non rattrapé sur le thread UI laisserait le hook installé et,
        // potentiellement, une touche injectée enfoncée. On tient à mourir proprement.
        Application.ThreadException += (_, e) => ReportAndQuit(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportAndQuit(e.ExceptionObject as Exception);

        Application.Run(new MainForm());
    }

    /// <summary>
    /// L'instance déjà en place reprend la main : on lui demande de se montrer plutôt que
    /// d'afficher un message qui ne mène nulle part. Si elle ne répond plus, on le dit et on
    /// propose de la terminer — c'est précisément le cas où l'utilisateur est coincé.
    /// </summary>
    private static void HandOffToExistingInstance()
    {
        var stuck = FindStuckInstances();

        if (stuck.Count == 0)
        {
            if (MainForm.ShowWindowMessage != 0)
            {
                Win32.PostMessage(Win32.HWND_BROADCAST, MainForm.ShowWindowMessage, IntPtr.Zero, IntPtr.Zero);
            }

            MessageBox.Show(
                "Mouse Remapper tourne déjà — sa fenêtre vient d'être ramenée au premier plan.\n" +
                "Elle est aussi accessible depuis l'icône de la zone de notification.",
                "Mouse Remapper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var answer = MessageBox.Show(
            "Une instance de Mouse Remapper est déjà lancée mais ne répond plus.\n\n" +
            "Veux-tu la terminer maintenant ? Il faudra ensuite relancer l'application.",
            "Mouse Remapper", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

        if (answer != DialogResult.Yes) return;

        foreach (var process in stuck)
        {
            try
            {
                process.Kill();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Impossible de terminer le processus {process.Id} : {ex.Message}",
                    "Mouse Remapper", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private static List<Process> FindStuckInstances()
    {
        var stuck = new List<Process>();
        var self = Environment.ProcessId;

        try
        {
            foreach (var process in Process.GetProcessesByName("MouseRemapper"))
            {
                if (process.Id == self) continue;

                // Responding interroge la boucle de messages : c'est exactement ce qui se
                // bloque quand le hook part en vrille.
                if (!process.HasExited && !process.Responding) stuck.Add(process);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Inspection des instances : {ex.Message}");
        }

        return stuck;
    }

    private static void ReportAndQuit(Exception? ex)
    {
        try
        {
            MessageBox.Show(
                "Mouse Remapper a rencontré une erreur inattendue et va se fermer.\n\n" +
                (ex?.ToString() ?? "(détail indisponible)"),
                "Mouse Remapper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch
        {
            // Si même la boîte de dialogue échoue, on sort quand même.
        }

        Environment.Exit(1);
    }
}
