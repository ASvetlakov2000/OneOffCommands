using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OneOffCommands.Helpers
{
    public sealed class SimpleCsvTable
    {
        public SimpleCsvTable()
        {
            Headers = new List<string>();
            Rows = new List<Dictionary<string, string>>();
        }

        public List<string> Headers { get; private set; }

        public List<Dictionary<string, string>> Rows { get; private set; }
    }

    public static class SimpleCsvHelper
    {
        private const char Delimiter = ';';
        private const char Quote = '"';

        public static StreamWriter CreateUtf8Writer(string filePath)
        {
            return new StreamWriter(filePath, false, new UTF8Encoding(true));
        }

        public static void WriteRow(StreamWriter writer, params string[] values)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }

            if (values == null)
            {
                writer.WriteLine();
                return;
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0)
                {
                    writer.Write(Delimiter);
                }

                writer.Write(EscapeValue(values[i]));
            }

            writer.WriteLine();
        }

        public static SimpleCsvTable ReadFileWithHeader(string filePath)
        {
            List<List<string>> rawRows = ReadRawRows(filePath);

            if (rawRows.Count == 0)
            {
                throw new InvalidDataException("CSV file is empty.");
            }

            SimpleCsvTable table = new SimpleCsvTable();
            List<string> headers = rawRows[0];

            // Header names are preserved because command code uses them as stable column identifiers.
            for (int i = 0; i < headers.Count; i++)
            {
                table.Headers.Add(headers[i] ?? string.Empty);
            }

            for (int rowIndex = 1; rowIndex < rawRows.Count; rowIndex++)
            {
                List<string> rawRow = rawRows[rowIndex];

                if (IsEmptyRow(rawRow))
                {
                    continue;
                }

                Dictionary<string, string> row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                for (int columnIndex = 0; columnIndex < table.Headers.Count; columnIndex++)
                {
                    string header = table.Headers[columnIndex];

                    if (string.IsNullOrWhiteSpace(header))
                    {
                        continue;
                    }

                    string value = string.Empty;

                    if (columnIndex < rawRow.Count && rawRow[columnIndex] != null)
                    {
                        value = rawRow[columnIndex];
                    }

                    row[header] = value;
                }

                table.Rows.Add(row);
            }

            return table;
        }

        public static string GetValue(Dictionary<string, string> row, string columnName)
        {
            if (row == null || string.IsNullOrWhiteSpace(columnName))
            {
                return string.Empty;
            }

            string value;

            if (row.TryGetValue(columnName, out value) && value != null)
            {
                return value;
            }

            return string.Empty;
        }

        public static bool HasHeader(SimpleCsvTable table, string columnName)
        {
            if (table == null || string.IsNullOrWhiteSpace(columnName))
            {
                return false;
            }

            for (int i = 0; i < table.Headers.Count; i++)
            {
                if (string.Equals(table.Headers[i], columnName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string EscapeValue(string value)
        {
            if (value == null)
            {
                value = string.Empty;
            }

            bool shouldQuote =
                value.IndexOf(Delimiter) >= 0 ||
                value.IndexOf(Quote) >= 0 ||
                value.IndexOf('\r') >= 0 ||
                value.IndexOf('\n') >= 0;

            // Excel-compatible escaping for semicolon-delimited CSV files.
            if (!shouldQuote)
            {
                return value;
            }

            return Quote + value.Replace("\"", "\"\"") + Quote;
        }

        private static List<List<string>> ReadRawRows(string filePath)
        {
            List<List<string>> rows = new List<List<string>>();

            using (StreamReader reader = new StreamReader(filePath, Encoding.UTF8, true))
            {
                List<string> currentRow = new List<string>();
                StringBuilder currentValue = new StringBuilder();
                bool isInsideQuotes = false;
                bool hasAnyCharacter = false;

                while (true)
                {
                    int rawCharacter = reader.Read();

                    if (rawCharacter == -1)
                    {
                        break;
                    }

                    hasAnyCharacter = true;
                    char character = (char)rawCharacter;

                    if (isInsideQuotes)
                    {
                        if (character == Quote)
                        {
                            if (reader.Peek() == Quote)
                            {
                                reader.Read();
                                currentValue.Append(Quote);
                            }
                            else
                            {
                                isInsideQuotes = false;
                            }
                        }
                        else
                        {
                            currentValue.Append(character);
                        }

                        continue;
                    }

                    if (character == Quote && currentValue.Length == 0)
                    {
                        isInsideQuotes = true;
                    }
                    else if (character == Delimiter)
                    {
                        currentRow.Add(currentValue.ToString());
                        currentValue.Length = 0;
                    }
                    else if (character == '\r')
                    {
                        if (reader.Peek() == '\n')
                        {
                            reader.Read();
                        }

                        AddCompletedRow(rows, currentRow, currentValue);
                        currentRow = new List<string>();
                        currentValue.Length = 0;
                    }
                    else if (character == '\n')
                    {
                        AddCompletedRow(rows, currentRow, currentValue);
                        currentRow = new List<string>();
                        currentValue.Length = 0;
                    }
                    else
                    {
                        currentValue.Append(character);
                    }
                }

                if (isInsideQuotes)
                {
                    throw new InvalidDataException("CSV file contains an unfinished quoted value.");
                }

                if (hasAnyCharacter || currentRow.Count > 0 || currentValue.Length > 0)
                {
                    AddCompletedRow(rows, currentRow, currentValue);
                }
            }

            return rows;
        }

        private static void AddCompletedRow(
            List<List<string>> rows,
            List<string> currentRow,
            StringBuilder currentValue)
        {
            currentRow.Add(currentValue.ToString());
            rows.Add(currentRow);
        }

        private static bool IsEmptyRow(List<string> row)
        {
            if (row == null || row.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < row.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(row[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
