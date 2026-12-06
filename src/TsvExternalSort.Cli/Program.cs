using TsvExternalSort.Core;

if (args.Length < 2 || args.Length > 3)
{
    Console.WriteLine("TSV External Sorter - сортування за третьою колонкою методом зовнішнього злиття.");
    Console.WriteLine("Використання:");
    Console.WriteLine("  dotnet run --project src/TsvExternalSort.Cli -- <input.tsv> <output.tsv> [chunk-rows]");
    Console.WriteLine("Приклад:");
    Console.WriteLine("  dotnet run --project src/TsvExternalSort.Cli -- data.smi sorted.smi 250000");
    return 1;
}

try
{
    int chunkRows = args.Length == 3 ? int.Parse(args[2]) : 250_000;
    var sorter = new ExternalTsvSorter(chunkRows);
    Console.WriteLine($"Вхідний файл: {Path.GetFullPath(args[0])}");
    Console.WriteLine($"Вихідний файл: {Path.GetFullPath(args[1])}");
    Console.WriteLine($"Розмір частини: {chunkRows:N0} рядків");
    Console.WriteLine("Сортування розпочато...");

    long lastReported = 0;
    sorter.Sort(args[0], args[1], rows =>
    {
        if (rows - lastReported >= chunkRows)
        {
            Console.WriteLine($"Оброблено рядків: {rows:N0}");
            lastReported = rows;
        }
    });

    Console.WriteLine("Готово! Відсортований файл збережено.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Помилка: {ex.Message}");
    return 2;
}
