# TSV External Sorter (C#)

A C# / .NET 8 command-line application that sorts TSV files by the numeric value in the **third column** using an external merge sort.

## How it works

1. Reads the input file sequentially, one line at a time.
2. Buffers up to the configured number of rows (250,000 by default).
3. Sorts each chunk in memory and writes it to a temporary binary file.
4. Merges the chunks using a priority queue, with no more than 64 chunks open at once. If there are more chunks, it performs multiple merge passes.
5. Writes the result to the output TSV file and removes the temporary files.

The entire input file is never loaded into memory. Rows with the same value in the third column retain their original relative order (stable sorting). Empty lines are skipped. A row with fewer than three columns or an invalid number in the third column produces a clear error that includes the line number.

## Requirements

- .NET SDK 8.0 or later
- Windows, Linux, or macOS
- Enough disk space for temporary chunks and the output file

Check your installed SDK:

```bash
dotnet --version
```

## Run from VS Code

1. Extract the project archive.
2. Open the project folder in VS Code.
3. Select **Terminal → New Terminal**.
4. Run the command below, replacing the file paths with your own:

```powershell
dotnet run --project src/TsvExternalSort.Cli -- "D:\data\input.tsv" "D:\data\sorted.tsv"
```

By default, each chunk contains up to 250,000 rows. You can change this by passing a third argument:

```powershell
dotnet run --project src/TsvExternalSort.Cli -- "D:\data\input.tsv" "D:\data\sorted.tsv" 100000
```

For large files, reduce `chunk-rows` if you are short on memory, or increase it if you have enough memory. External sorting requires free disk space; temporary chunks may use approximately as much space as the input file.

## Run the test

```powershell
dotnet run --project tests/TsvExternalSort.Tests
```

The test checks numeric sorting, negative values, and stable ordering of rows with equal keys. It creates temporary input and output files and removes them when finished.

## Project structure

```text
sorted-practice/
├── src/
│   ├── TsvExternalSort.Core/
│   │   ├── ExternalTsvSorter.cs
│   │   └── TsvExternalSort.Core.csproj
│   └── TsvExternalSort.Cli/
│       ├── Program.cs
│       └── TsvExternalSort.Cli.csproj
├── tests/
│   └── TsvExternalSort.Tests/
│       ├── Program.cs
│       └── TsvExternalSort.Tests.csproj
├── TsvExternalSort.sln
└── README.md
```

## Notes

- The third column is parsed as a number using a period as the decimal separator, regardless of the Windows regional settings.
- Any columns after the third are preserved unchanged.
- The result is first written to a `.partial` file and moved to the requested output path after a successful merge.
- Do not use the same path for the input and output files.
