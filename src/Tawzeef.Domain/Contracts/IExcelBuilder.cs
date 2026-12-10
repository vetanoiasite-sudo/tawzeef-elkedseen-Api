namespace Tawzeef.Domain.Contracts;

/// <summary>2026-12-10 (product owner): the office downloads its lists and reports as Excel. One
/// sheet = a title row of column headers plus data rows. Cell values may be string, number,
/// decimal, bool, DateTime (already in Egypt time) or DateOnly; null = empty cell.</summary>
public sealed record ExcelSheet(string Name, IReadOnlyList<string> Headers, IReadOnlyList<object?[]> Rows);

/// <summary>Builds a real .xlsx (right-to-left sheets, bold frozen header row with filters,
/// readable dates) — implemented in Infrastructure with ClosedXML.</summary>
public interface IExcelBuilder
{
    byte[] Build(IReadOnlyList<ExcelSheet> sheets);
}
