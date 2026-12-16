// PROTOTYPE (branch prototype/wpf-viewer): prints what the WPF viewer shows, to check the model on Linux.
// Usage: dotnet run --project src/OrcaMDF.ViewerPrototype.Dump -- <file.mdf> [table]
using OrcaMDF.ViewerPrototype.Model;
using System;
using System.Linq;

using var session = Session.Open(args[0]);
Console.WriteLine("Tables: " + string.Join(", ", session.Tables.Select(t => t.Name)));

var table = args.Length > 1 ? session.Tables.Single(t => t.Name == args[1]) : session.Tables[0];
var scan = session.Scan(table);
Console.WriteLine($"\n{table.Name}: pages {scan.PagesRead}, rows {scan.RowsRead}, failed {scan.RowsFailed}, kept {scan.Rows.Count}");
foreach (var (column, counts) in scan.ValuesPerStatus)
	Console.WriteLine($"  {column,-20} " + string.Join(" ", counts.Where(c => c.Value > 0).Select(c => $"{c.Key}={c.Value}")));

foreach (var row in scan.Rows.Take(3))
	Console.WriteLine($"  {row.Location}  " + string.Join(" | ", row.Values.Select(PageView.Show)));

var first = scan.Rows[0].Location;
var page = session.Page(first.FileID, first.PageID);
Console.WriteLine($"\nPage {first.FileID}:{first.PageID}, {page.Slots.Count} slots");
foreach (var h in page.HeaderFields().Take(6))
	Console.WriteLine($"  {h.Key} = {h.Value}");

var fields = page.RecordFields(first.Slot, table);
Console.WriteLine($"\nRecord in slot {first.Slot}:");
foreach (var f in fields)
	Console.WriteLine("  " + f);

Console.WriteLine("\nHex around the record (kind initial per byte):");
int startLine = page.Slots[first.Slot].Offset / 16;
foreach (var line in page.HexLines(fields).Skip(startLine).Take(6))
	Console.WriteLine($"  {line.Offset}  " + string.Join(" ", line.Cells.Select(c => c.Hex)) + "  " + string.Concat(line.Cells.Select(c => c.Kind.ToString()[0])));
