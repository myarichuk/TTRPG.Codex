using Codex.ContentImport;
using Codex.ContentImport.Bfrd;

// Usage:
//   dotnet run --project tools/Codex.ContentImport -- srd5e --source <dir> --out <pack-dir> [--download] [--edition 2024|2014]
//
// --source   directory holding the 5e-bits JSON files (5e-SRD-Classes.json, ...). With --download
//            the files are fetched there first, from the pinned upstream commit.
// --out      the pack directory to (re)create, e.g. content/systems/srd5e/packs/srd-5.2.1
//
//   dotnet run --project tools/Codex.ContentImport -- fitd --source <srd.md or dir> --out <pack-dir> [--download]
//
// fitd converts the Forged in the Dark SRD (Markdown transcription, pinned commit) the same way.
//
//   dotnet run --project tools/Codex.ContentImport -- bfrd --source <pdf or dir> --out <pack-dir> [--download]
//
// bfrd converts the Black Flag Reference Document, from the publisher's PDF (pinned by its hash).
//
// The tool only transforms. Licensing is handled by the manifest it writes: the verbatim SRD 5.2.1
// attribution statement (CC-BY-4.0), a modification notice, and the 5e-bits MIT notice for the JSON
// transcription the data was read from.

if (args.Length > 0 && args[0] == "degrees")
{
    return Codex.ContentImport.Degrees.DegreesCommand.Run(args[1..], Console.Out, Console.Error);
}

var options = ImportOptions.Parse(args);
if (options == null)
{
    Console.Error.WriteLine(ImportOptions.Usage);
    return 2;
}

try
{
    ImportResult result;
    if (options.Command == "fitd")
    {
        if (options.Download)
        {
            await FitdSrdSource.DownloadAsync(options.Source, Console.Out);
        }

        result = await new FitdSrdImporter(FitdSrdSource.FindFile(options.Source)).ImportAsync(options.Out, Console.Out);
    }
    else if (options.Command == "bfrd")
    {
        if (options.Download)
        {
            await BfrdSource.DownloadAsync(options.Source, Console.Out);
        }

        result = await new BfrdImporter(BfrdSource.Read(options.Source)).ImportAsync(options.Out);
    }
    else
    {
        if (options.Download)
        {
            await SrdDownloader.DownloadAsync(options.Source, options.Edition, Console.Out);
        }

        result = await new Srd5eImporter(options.Source, options.Edition).ImportAsync(options.Out, Console.Out);
    }

    Console.WriteLine($"Wrote {result.EntryCount} entries across {result.Types.Count} types to {options.Out}");
    foreach (var (type, count) in result.Types.OrderBy(t => t.Key))
    {
        Console.WriteLine($"  {type,-12} {count,5}");
    }

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
