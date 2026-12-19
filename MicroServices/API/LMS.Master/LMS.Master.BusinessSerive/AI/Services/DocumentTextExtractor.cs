using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.DTO.AI;
using NPOI.HSSF.UserModel;
using NPOI.HWPF.Extractor;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;
using UglyToad.PdfPig;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class DocumentTextExtractor : IDocumentTextExtractor
    {
        public Task<DocumentTextExtractionResult> ExtractAsync(
            string filePath,
            string extension,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var text = extension.ToLowerInvariant() switch
            {
                ".pdf" => ExtractPdf(filePath),
                ".doc" => ExtractLegacyWord(filePath),
                ".docx" => ExtractOpenXmlWord(filePath),
                ".xls" => ExtractLegacyExcel(filePath),
                ".xlsx" => ExtractOpenXmlExcel(filePath),
                ".csv" => ExtractCsv(filePath),
                _ => throw new InvalidDataException($"Unsupported document extension: {extension}")
            };

            var normalizedText = Normalize(text);
            return Task.FromResult(new DocumentTextExtractionResult(normalizedText));
        }

        private static string ExtractPdf(string filePath)
        {
            var builder = new StringBuilder();
            using var document = PdfDocument.Open(filePath);
            foreach (var page in document.GetPages())
            {
                AppendLine(builder, page.Text);
            }

            return builder.ToString();
        }

        private static string ExtractCsv(string filePath)
        {
            var bytes = File.ReadAllBytes(filePath);

            if (bytes.Length == 0)
            {
                return string.Empty;
            }

            var utf8Strict = new UTF8Encoding(false, true);
            string csvText;
            try
            {
                csvText = utf8Strict.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidDataException("CSV files must be UTF-8 encoded.");
            }

            var rows = ParseCsvRows(csvText);
            if (rows.Count == 0)
            {
                return string.Empty;
            }

            var normalizedRows = rows
                .Where(row => row.Any(cell => !string.IsNullOrWhiteSpace(cell)))
                .Select(row => row.Select(cell => (cell ?? string.Empty).Trim()).ToList())
                .ToList();

            if (normalizedRows.Count == 0)
            {
                return string.Empty;
            }

            var headers = normalizedRows[0];
            var hasHeader = headers.Any(cell => !string.IsNullOrWhiteSpace(cell));
            var dataRows = normalizedRows.Skip(1).ToList();

            var builder = new StringBuilder();

            if (hasHeader)
            {
                AppendLine(builder, "Columns: " + string.Join(" | ", headers.Where(h => !string.IsNullOrWhiteSpace(h))));
            }

            if (dataRows.Count == 0)
            {
                return builder.ToString();
            }

            for (var rowIndex = 0; rowIndex < dataRows.Count; rowIndex++)
            {
                var row = dataRows[rowIndex];
                var maxColumns = Math.Max(headers.Count, row.Count);
                var rowParts = new List<string>();

                for (var columnIndex = 0; columnIndex < maxColumns; columnIndex++)
                {
                    var value = columnIndex < row.Count ? row[columnIndex] : string.Empty;
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    var label = hasHeader && columnIndex < headers.Count && !string.IsNullOrWhiteSpace(headers[columnIndex])
                        ? headers[columnIndex]
                        : $"Column {columnIndex + 1}";

                    rowParts.Add($"{label}: {value}");
                }

                if (rowParts.Count > 0)
                {
                    AppendLine(builder, $"Row {rowIndex + 1}: {string.Join(" | ", rowParts)}");
                }
            }

            return builder.ToString();
        }

        private static List<List<string>> ParseCsvRows(string csvText)
        {
            var rows = new List<List<string>>();
            var currentRow = new List<string>();
            var currentCell = new StringBuilder();
            var inQuotes = false;

            for (var i = 0; i < csvText.Length; i++)
            {
                var currentChar = csvText[i];

                if (inQuotes)
                {
                    if (currentChar == '"')
                    {
                        var nextIsEscapedQuote = i + 1 < csvText.Length && csvText[i + 1] == '"';
                        if (nextIsEscapedQuote)
                        {
                            currentCell.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        currentCell.Append(currentChar);
                    }

                    continue;
                }

                if (currentChar == '"')
                {
                    inQuotes = true;
                    continue;
                }

                if (currentChar == ',')
                {
                    currentRow.Add(currentCell.ToString());
                    currentCell.Clear();
                    continue;
                }

                if (currentChar == '\r' || currentChar == '\n')
                {
                    currentRow.Add(currentCell.ToString());
                    currentCell.Clear();

                    if (currentRow.Any(cell => !string.IsNullOrWhiteSpace(cell)))
                    {
                        rows.Add(currentRow);
                    }

                    currentRow = new List<string>();

                    if (currentChar == '\r' && i + 1 < csvText.Length && csvText[i + 1] == '\n')
                    {
                        i++;
                    }

                    continue;
                }

                currentCell.Append(currentChar);
            }

            currentRow.Add(currentCell.ToString());
            if (currentRow.Any(cell => !string.IsNullOrWhiteSpace(cell)))
            {
                rows.Add(currentRow);
            }

            return rows;
        }

        private static string ExtractLegacyWord(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            var extractor = new WordExtractor(stream);
            return string.Join(Environment.NewLine, extractor.ParagraphText);
        }

        private static string ExtractOpenXmlWord(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            var document = new XWPFDocument(stream);
            var builder = new StringBuilder();

            foreach (var paragraph in document.Paragraphs)
            {
                AppendLine(builder, paragraph.Text);
            }

            foreach (var table in document.Tables)
            {
                foreach (var row in table.Rows)
                {
                    AppendLine(builder, string.Join(" | ", row.GetTableCells().Select(cell => cell.GetText())));
                }
            }

            return builder.ToString();
        }

        private static string ExtractLegacyExcel(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            var workbook = new HSSFWorkbook(stream);
            return ExtractWorkbook(workbook);
        }

        private static string ExtractOpenXmlExcel(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            var workbook = new XSSFWorkbook(stream);
            return ExtractWorkbook(workbook);
        }

        private static string ExtractWorkbook(IWorkbook workbook)
        {
            var builder = new StringBuilder();
            var formatter = new DataFormatter();

            for (var sheetIndex = 0; sheetIndex < workbook.NumberOfSheets; sheetIndex++)
            {
                var sheet = workbook.GetSheetAt(sheetIndex);
                AppendLine(builder, sheet.SheetName);

                for (var rowIndex = sheet.FirstRowNum; rowIndex <= sheet.LastRowNum; rowIndex++)
                {
                    var row = sheet.GetRow(rowIndex);
                    if (row is null)
                    {
                        continue;
                    }

                    var cells = Enumerable.Range(0, Math.Max(0, (int)row.LastCellNum))
                        .Select(cellIndex => row.GetCell(cellIndex))
                        .Where(cell => cell != null)
                        .Select(cell => formatter.FormatCellValue(cell))
                        .Where(value => !string.IsNullOrWhiteSpace(value));
                    AppendLine(builder, string.Join(" | ", cells));
                }
            }

            return builder.ToString();
        }

        private static string Normalize(string text)
        {
            var lines = text
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Regex.Replace(line, @"\s+", " ").Trim())
                .Where(line => line.Length > 0);

            return string.Join(Environment.NewLine, lines);
        }

        private static void AppendLine(StringBuilder builder, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                builder.AppendLine(value);
            }
        }
    }
}
