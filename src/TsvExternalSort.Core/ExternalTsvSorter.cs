using System.Globalization;
using System.Text;

namespace TsvExternalSort.Core;

/// <summary>Sorts a tab-separated file by its third column without loading the whole file into RAM.</summary>
public sealed class ExternalTsvSorter
{
    private readonly int _chunkRows;

    public ExternalTsvSorter(int chunkRows = 250_000)
    {
        if (chunkRows < 1) throw new ArgumentOutOfRangeException(nameof(chunkRows));
        _chunkRows = chunkRows;
    }

    public void Sort(string inputPath, string outputPath, Action<long>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        inputPath = Path.GetFullPath(inputPath);
        outputPath = Path.GetFullPath(outputPath);
        if (!File.Exists(inputPath)) throw new FileNotFoundException("Input file was not found.", inputPath);
        if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Input and output paths must be different.");

        string outputDirectory = Path.GetDirectoryName(outputPath)!;
        Directory.CreateDirectory(outputDirectory);
        string tempDirectory = Path.Combine(outputDirectory, $".tsv-sort-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        try
        {
            List<string> runs = CreateSortedRuns(inputPath, tempDirectory, progress);
            MergeRuns(runs, outputPath);
        }
        finally
        {
            try { Directory.Delete(tempDirectory, recursive: true); }
            catch { /* Preserve the original exception; temporary files can be removed manually. */ }
        }
    }

    private List<string> CreateSortedRuns(string inputPath, string tempDirectory, Action<long>? progress)
    {
        var runs = new List<string>();
        var chunk = new List<SortRecord>(_chunkRows);
        long lineNumber = 0;
        long totalRows = 0;

        using var reader = new StreamReader(inputPath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
            bufferSize: 1 << 20);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            if (line.Length == 0) continue;
            double key = ParseThirdColumn(line, lineNumber);
            chunk.Add(new SortRecord(key, totalRows++, line));

            if (chunk.Count >= _chunkRows)
            {
                runs.Add(WriteSortedRun(chunk, tempDirectory, runs.Count));
                chunk.Clear();
                progress?.Invoke(totalRows);
            }
        }

        if (chunk.Count > 0)
        {
            runs.Add(WriteSortedRun(chunk, tempDirectory, runs.Count));
            progress?.Invoke(totalRows);
        }
        return runs;
    }

    private static double ParseThirdColumn(string line, long lineNumber)
    {
        int firstTab = line.IndexOf('\t');
        int secondTab = firstTab < 0 ? -1 : line.IndexOf('\t', firstTab + 1);
        if (firstTab < 0 || secondTab < 0 || secondTab == line.Length - 1)
            throw new InvalidDataException($"Line {lineNumber}: expected at least 3 tab-separated columns.");

        int thirdTab = line.IndexOf('\t', secondTab + 1);
        ReadOnlySpan<char> value = thirdTab < 0
            ? line.AsSpan(secondTab + 1)
            : line.AsSpan(secondTab + 1, thirdTab - secondTab - 1);

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double key)
            || !double.IsFinite(key))
            throw new InvalidDataException($"Line {lineNumber}: third column '{value.ToString()}' is not a valid finite number.");
        return key;
    }

    private static string WriteSortedRun(List<SortRecord> records, string tempDirectory, int runNumber)
    {
        records.Sort(static (a, b) =>
        {
            int byKey = a.Key.CompareTo(b.Key);
            return byKey != 0 ? byKey : a.Ordinal.CompareTo(b.Ordinal);
        });

        string path = Path.Combine(tempDirectory, $"run-{runNumber:D6}.bin");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20,
            FileOptions.SequentialScan);
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        foreach (SortRecord record in records)
        {
            writer.Write(record.Key);
            writer.Write(record.Ordinal);
            writer.Write(record.Line);
        }
        return path;
    }

    private static void MergeRuns(IReadOnlyList<string> initialRuns, string outputPath)
    {
        const int maxOpenRuns = 64;
        var runs = initialRuns.ToList();
        int pass = 0;

        // Multi-pass merge keeps the number of simultaneously open files bounded.
        while (runs.Count > maxOpenRuns)
        {
            var nextPass = new List<string>();
            for (int offset = 0; offset < runs.Count; offset += maxOpenRuns)
            {
                List<string> group = runs.Skip(offset).Take(maxOpenRuns).ToList();
                string mergedPath = Path.Combine(Path.GetDirectoryName(group[0])!,
                    $"merge-{pass:D3}-{nextPass.Count:D6}.bin");
                MergeBinaryGroup(group, mergedPath);
                nextPass.Add(mergedPath);
                foreach (string oldRun in group) File.Delete(oldRun);
            }
            runs = nextPass;
            pass++;
        }

        string partialOutput = outputPath + ".partial";
        try
        {
            var readers = new List<RunReader>(runs.Count);
            try
            {
                var queue = new PriorityQueue<(int ReaderIndex, SortRecord Record), (double Key, long Ordinal)>();
                for (int i = 0; i < runs.Count; i++)
                {
                    var runReader = new RunReader(runs[i]);
                    readers.Add(runReader);
                    SortRecord? record = runReader.ReadNext();
                    if (record is not null)
                        queue.Enqueue((i, record), (record.Key, record.Ordinal));
                }

                using var output = new StreamWriter(new FileStream(partialOutput, FileMode.Create, FileAccess.Write,
                    FileShare.None, 1 << 20, FileOptions.SequentialScan), new UTF8Encoding(false));
                while (queue.TryDequeue(out var item, out _))
                {
                    output.WriteLine(item.Record.Line);
                    SortRecord? next = readers[item.ReaderIndex].ReadNext();
                    if (next is not null)
                        queue.Enqueue((item.ReaderIndex, next), (next.Key, next.Ordinal));
                }
            }
            finally
            {
                foreach (RunReader reader in readers) reader.Dispose();
            }
            File.Move(partialOutput, outputPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(partialOutput)) File.Delete(partialOutput); } catch { }
            throw;
        }
    }

    private static void MergeBinaryGroup(IReadOnlyList<string> paths, string outputPath)
    {
        var readers = new List<RunReader>(paths.Count);
        try
        {
            var queue = new PriorityQueue<(int ReaderIndex, SortRecord Record), (double Key, long Ordinal)>();
            for (int i = 0; i < paths.Count; i++)
            {
                var runReader = new RunReader(paths[i]);
                readers.Add(runReader);
                SortRecord? record = runReader.ReadNext();
                if (record is not null)
                    queue.Enqueue((i, record), (record.Key, record.Ordinal));
            }

            using var writer = new BinaryWriter(new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1 << 20, FileOptions.SequentialScan), Encoding.UTF8);
            while (queue.TryDequeue(out var item, out _))
            {
                writer.Write(item.Record.Key);
                writer.Write(item.Record.Ordinal);
                writer.Write(item.Record.Line);
                SortRecord? next = readers[item.ReaderIndex].ReadNext();
                if (next is not null)
                    queue.Enqueue((item.ReaderIndex, next), (next.Key, next.Ordinal));
            }
        }
        finally
        {
            foreach (RunReader reader in readers) reader.Dispose();
        }
    }

    private sealed record SortRecord(double Key, long Ordinal, string Line);

    private sealed class RunReader : IDisposable
    {
        private readonly BinaryReader _reader;
        public RunReader(string path)
        {
            _reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                1 << 16, FileOptions.SequentialScan), Encoding.UTF8);
        }

        public SortRecord? ReadNext()
        {
            if (_reader.BaseStream.Position >= _reader.BaseStream.Length) return null;
            return new SortRecord(_reader.ReadDouble(), _reader.ReadInt64(), _reader.ReadString());
        }

        public void Dispose() => _reader.Dispose();
    }
}
