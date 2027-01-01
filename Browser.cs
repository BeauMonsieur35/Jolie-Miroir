using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace JolieMiroir;

// Une tenue lue sur une page, telle que le site l'écrit.
public sealed record PagePiece(string Slot, string Name, string[] Dyes);
public sealed record PageOutfit(string Title, PagePiece[] Pieces);

// La fenêtre de navigation : un programme à part (dossier Navigateur), pour qu'une page ne puisse pas gêner le jeu.
internal sealed class Browser : IDisposable
{
    private const int Longest = 20000;
    private static readonly JsonSerializerOptions Names = new() { PropertyNameCaseInsensitive = true };
    private readonly ConcurrentQueue<PageOutfit> received = new();
    private Process? process;

    // Ouvre la fenêtre, ou la ramène devant. Rend pourquoi c'est impossible, ou null.
    public string? Open()
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.StandardInput.WriteLine("montre");
                return null;
            }

            process?.Dispose();
            process = null;
            var folder = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "navigateur");
            var file = Path.Combine(folder, "JolieMiroirNavigateur.exe");
            if (!File.Exists(file)) return "La fenêtre de navigation manque dans le dossier du plugin.";
            var start = new ProcessStartInfo(file)
            {
                WorkingDirectory = folder, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
            };
            start.ArgumentList.Add(Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "navigateur"));
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            var made = Process.Start(start);
            if (made == null) return "La fenêtre de navigation ne s'ouvre pas.";
            made.StandardInput.AutoFlush = true;
            made.OutputDataReceived += (_, e) => Read(e.Data);
            made.BeginOutputReadLine();
            process = made;
            return null;
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Fenêtre de navigation non ouverte");
            return "La fenêtre de navigation ne s'ouvre pas.";
        }
    }

    public PageOutfit? Next() => received.TryDequeue(out var page) ? page : null;

    // Ce texte vient d'une page : jamais cru sur parole, seulement comparé aux noms du jeu.
    private void Read(string? line)
    {
        if (string.IsNullOrEmpty(line) || line.Length > Longest) return;
        try
        {
            if (JsonSerializer.Deserialize<PageOutfit>(line, Names) is not { Pieces: { Length: > 0 and <= 40 } pieces } page) return;
            if (pieces.Any(p => p?.Name == null || p.Slot == null || p.Dyes == null || p.Dyes.Contains(null))) return;
            received.Enqueue(page with { Title = page.Title ?? string.Empty });
        }
        catch (JsonException e) { Plugin.Log.Warning(e, "Tenue illisible"); }
    }

    // Son entrée fermée, la fenêtre se ferme d'elle-même.
    public void Dispose()
    {
        if (process == null) return;
        try { process.StandardInput.Close(); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }

        process.Dispose();
        process = null;
    }
}
