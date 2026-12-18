using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NPOI.HSSF.UserModel;
using NPOI.HWPF.Extractor;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;
using UglyToad.PdfPig;

namespace LMSWebUI.Services.AI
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
                        .Where(cell => cell is not null)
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

        private static void AppendLine(StringBuilder builder, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                builder.AppendLine(value);
            }
        }
    }
}
