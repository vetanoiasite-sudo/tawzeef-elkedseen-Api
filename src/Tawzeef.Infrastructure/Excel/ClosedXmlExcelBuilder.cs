using ClosedXML.Excel;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Infrastructure.Excel;

/// <summary>2026-12-10 (product owner): the office's Excel downloads. Arabic sheets read right to
/// left; the header row is bold, coloured, frozen and filterable; dates keep their Egypt wall-clock
/// value (callers convert from UTC first) in a readable format; columns sized to their content.</summary>
public sealed class ClosedXmlExcelBuilder : IExcelBuilder
{
    private const int MaxColumnWidth = 60;

    public byte[] Build(IReadOnlyList<ExcelSheet> sheets)
    {
        using var workbook = new XLWorkbook { RightToLeft = true };
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheet in sheets)
        {
            var ws = workbook.Worksheets.Add(UniqueName(sheet.Name, usedNames));
            ws.RightToLeft = true;

            for (var c = 0; c < sheet.Headers.Count; c++)
                ws.Cell(1, c + 1).Value = sheet.Headers[c];

            for (var r = 0; r < sheet.Rows.Count; r++)
            {
                var row = sheet.Rows[r];
                for (var c = 0; c < row.Length && c < sheet.Headers.Count; c++)
                    SetCell(ws.Cell(r + 2, c + 1), row[c]);
            }

            var header = ws.Range(1, 1, 1, Math.Max(sheet.Headers.Count, 1));
            header.Style.Font.Bold = true;
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#3B37C8");
            header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Row(1).Height = 22;
            ws.SheetView.FreezeRows(1);

            if (sheet.Headers.Count > 0)
            {
                ws.Range(1, 1, Math.Max(sheet.Rows.Count + 1, 1), sheet.Headers.Count).SetAutoFilter();
                ws.Columns(1, sheet.Headers.Count).AdjustToContents();
                foreach (var column in ws.Columns(1, sheet.Headers.Count))
                    column.Width = Math.Min(Math.Max(column.Width + 2, 10), MaxColumnWidth);
            }
        }

        if (workbook.Worksheets.Count == 0) workbook.Worksheets.Add("فارغ");

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SetCell(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                return;
            case DateTime dt:
                cell.Value = dt;
                cell.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm AM/PM";
                return;
            case DateOnly d:
                cell.Value = d.ToDateTime(TimeOnly.MinValue);
                cell.Style.DateFormat.Format = "yyyy-mm-dd";
                return;
            case decimal m:
                cell.Value = m;
                cell.Style.NumberFormat.Format = "#,##0.##";
                return;
            case int or long or short or byte:
                cell.Value = Convert.ToDouble(value);
                return;
            case double db:
                cell.Value = db;
                return;
            case bool b:
                cell.Value = b ? "نعم" : "لا";
                return;
            default:
                // Text — kept as text even when it's all digits (national ID, phone) so Excel
                // doesn't turn it into a number and drop leading zeros / show it as 2.9E+13.
                cell.SetValue(value.ToString() ?? string.Empty);
                cell.Style.NumberFormat.Format = "@";
                return;
        }
    }

    /// <summary>Excel sheet names: max 31 chars, no []:*?/\ and unique per workbook.</summary>
    private static string UniqueName(string name, HashSet<string> used)
    {
        var clean = new string(name.Where(ch => "[]:*?/\\".IndexOf(ch) < 0).ToArray()).Trim();
        if (clean.Length == 0) clean = "ورقة";
        if (clean.Length > 31) clean = clean[..31];
        var candidate = clean;
        for (var i = 2; !used.Add(candidate); i++)
        {
            var suffix = $" {i}";
            candidate = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return candidate;
    }
}
