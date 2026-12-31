using System.Diagnostics.CodeAnalysis;

namespace Teddy.Import;

[ExcludeFromCodeCoverage(Justification = "Process entry point: hands over to ImportCli, which is fully tested.")]
internal static class Program
{
    public static int Main(string[] args) => ImportCli.Run(args, Console.Out, Console.Error);
}
