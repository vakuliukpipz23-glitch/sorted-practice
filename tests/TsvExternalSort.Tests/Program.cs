using TsvExternalSort.Core;

string directory = Path.Combine(Path.GetTempPath(), "tsv-sort-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    string input = Path.Combine(directory, "input.tsv");
    string output = Path.Combine(directory, "output.tsv");
    await File.WriteAllLinesAsync(input, new[]
    {
        "mol-C\t3\t10.5", "mol-A\t1\t-2.25", "mol-B\t2\t0", "mol-D\t4\t-2.25"
    });

    new ExternalTsvSorter(chunkRows: 2).Sort(input, output);
    string[] actual = await File.ReadAllLinesAsync(output);
    string[] expected = { "mol-A\t1\t-2.25", "mol-D\t4\t-2.25", "mol-B\t2\t0", "mol-C\t3\t10.5" };
    if (!actual.SequenceEqual(expected))
        throw new Exception("Sorting test failed. Actual: " + string.Join(" | ", actual));

    Console.WriteLine("OK: сортування за третьою колонкою та стабільність однакових ключів.");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
