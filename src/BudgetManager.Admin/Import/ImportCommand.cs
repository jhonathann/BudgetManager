using System.Text;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Admin.Import;

/// <summary>
/// What the import commands share (<c>import</c>, #27; <c>import-wealth</c>, #182): the file piped in, read and handed to
/// the import, and every refusal ending in "Nothing was imported."
/// </summary>
internal static class ImportCommand
{
    /// <param name="command">The command's name, for the line that says how to run it.</param>
    /// <param name="input">What was piped in.</param>
    /// <param name="error">Where refusals go.</param>
    /// <param name="apply">Applies the file and prints what it did.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public static async Task<int> RunAsync<TRequest>(string command, Stream input, TextWriter error, Func<TRequest, Task> apply, CancellationToken cancellationToken)
        where TRequest : class
    {
        // Said first, so a forgotten "< file" isn't a silent wait.
        await error.WriteLineAsync("Reading the import file from standard input...");
        var bytes = await ReadAtMostAsync(input, AdminCli.MaxImportBytes + 1, cancellationToken);
        if (bytes.Length > AdminCli.MaxImportBytes)
        {
            return await RefuseAsync(error, $"That's more than {AdminCli.MaxImportBytes / (1024 * 1024)} MB: not an import file.");
        }

        var json = WithoutByteOrderMark(bytes);
        if (json.All(b => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
        {
            await error.WriteLineAsync($"Nothing was piped in. Run it as: docker compose run --rm -T admin {command} --by \"<name>\" < x.import.json");
            return AdminCli.UsageError;
        }

        try
        {
            await apply(JsonSerializer.Deserialize<TRequest>(json, ContractJson.Options)
                ?? throw new InvalidValueException("$", "The file holds nothing (null)."));
            return AdminCli.Success;
        }
        catch (JsonException exception)
        {
            return await RefuseAsync(error, $"That isn't an import file: {exception.Message}");
        }
        catch (InvalidValueException refusal)
        {
            return await RefuseAsync(error, $"{refusal.Field}: {refusal.Message}");
        }
        catch (RefusalException refusal)
        {
            return await RefuseAsync(error, refusal.Message);
        }
    }

    /// <summary>Up to <paramref name="limit"/> bytes of the stream, so a wrong file piped in can't fill the server's memory.</summary>
    private static async Task<byte[]> ReadAtMostAsync(Stream input, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        int read;
        while (buffer.Length < limit && (read = await input.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit - buffer.Length)), cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>The bytes without a leading UTF-8 byte-order mark (Notepad's "UTF-8 with BOM", for a file edited by hand).</summary>
    private static byte[] WithoutByteOrderMark(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;

    private static async Task<int> RefuseAsync(TextWriter error, string message)
    {
        await error.WriteLineAsync($"{message} Nothing was imported.");
        return AdminCli.Refused;
    }
}
