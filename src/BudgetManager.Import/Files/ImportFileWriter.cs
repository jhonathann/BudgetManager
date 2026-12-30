using System.Text.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Import.Files;

/// <summary>
/// Where and how an import file is written (D30). It holds real names and amounts, so it must end in
/// <see cref="Suffix"/> (gitignored, left out of the image's build), be outside any git repository, and not replace a
/// file already there.
/// </summary>
public static class ImportFileWriter
{
    public const string Suffix = ".import.json";

    /// <summary>Why the import file can't go where asked; null when it can.</summary>
    public static string? Problem(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.EndsWith(Suffix, StringComparison.Ordinal)) // exactly, as the ignore rules match it
        {
            return $"The import file's name must end in \"{Suffix}\" (gitignored: it holds real names and amounts).";
        }

        if (File.Exists(full))
        {
            return $"{full} already exists: choose a new name, or delete it first.";
        }

        for (var folder = Path.GetDirectoryName(full); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git")))
            {
                return $"{full} is inside a git repository ({folder}): write the import file outside it.";
            }
        }

        return null;
    }

    /// <summary>
    /// Ends a command: writes what was read to <paramref name="path"/> and says so, or says on <paramref name="error"/> why
    /// nothing was written (<paramref name="request"/> is null when there were errors). Returns the exit code.
    /// </summary>
    public static int Save<T>(T? request, string path, TextWriter output, TextWriter error)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if ((request is null ? "Nothing written: fix the errors above and run it again." : Write(request, path)) is { } problem)
        {
            error.WriteLine(problem);
            return ExitCodes.Refused;
        }

        output.WriteLine($"Written: {path}");
        return ExitCodes.Success;
    }

    /// <summary>
    /// Writes the request; why it couldn't, or null once written. The place is checked here too, so no caller can skip
    /// <see cref="Problem"/>. Written whole under a temporary name first (a new file, never over one, still matching the
    /// ignore rule), then moved into place (never over a file): a failure leaves no half file with real data under the
    /// final name.
    /// </summary>
    private static string? Write<T>(T request, string path)
    {
        if (Problem(path) is { } problem)
        {
            return problem;
        }

        var partial = string.Concat(path.AsSpan(0, path.Length - Suffix.Length), ".partial", Suffix);
        FileStream stream;
        try
        {
            stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't write {path}: {e.Message}"; // the temporary name is taken, or the folder isn't there: nothing of ours to remove
        }

        try
        {
            using (stream)
            {
                stream.Write(JsonSerializer.SerializeToUtf8Bytes(request, ContractJson.Options));
            }

            File.Move(partial, path, overwrite: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(partial); // ours: just written
            return $"Couldn't write {path}: {e.Message}";
        }

        return null;
    }
}
