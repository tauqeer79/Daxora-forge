using System.Text;

namespace DataEngineering.Connectors.Files;

/// <summary>
/// Streaming RFC 4180 reader: quoted fields, doubled quotes, delimiters and line breaks inside quotes.
/// Holds one record in memory at a time, so it is safe on files of any size.
/// </summary>
public sealed class CsvRecordReader : IDisposable
{
    private readonly TextReader _reader;
    private readonly char _delimiter;
    private readonly StringBuilder _field = new();

    public CsvRecordReader(TextReader reader, char delimiter = ',')
    {
        _reader = reader;
        _delimiter = delimiter;
    }

    public long LineNumber { get; private set; }

    /// <summary>Reads the next record, or returns null at end of input.</summary>
    public List<string>? Read()
    {
        var fields = new List<string>();
        _field.Clear();
        var inQuotes = false;
        var sawAny = false;

        while (true)
        {
            var i = _reader.Read();
            if (i < 0)
            {
                if (!sawAny) return null;
                fields.Add(_field.ToString());
                LineNumber++;
                return fields;
            }
            sawAny = true;
            var ch = (char)i;

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (_reader.Peek() == '"') { _reader.Read(); _field.Append('"'); }
                    else inQuotes = false;
                }
                else
                {
                    if (ch == '\n') LineNumber++;
                    _field.Append(ch);
                }
                continue;
            }

            if (ch == '"' && _field.Length == 0) { inQuotes = true; continue; }
            if (ch == _delimiter) { fields.Add(_field.ToString()); _field.Clear(); continue; }
            if (ch == '\r')
            {
                if (_reader.Peek() == '\n') _reader.Read();
                fields.Add(_field.ToString());
                LineNumber++;
                return fields;
            }
            if (ch == '\n')
            {
                fields.Add(_field.ToString());
                LineNumber++;
                return fields;
            }
            _field.Append(ch);
        }
    }

    public static char ParseDelimiter(string value) => value switch
    {
        "" or "," or "Comma" => ',',
        ";" or "Semicolon" => ';',
        "|" or "Pipe" => '|',
        "\\t" or "\t" or "Tab" => '\t',
        _ when value.Length == 1 => value[0],
        _ => throw new ArgumentException($"Unsupported delimiter '{value}'.")
    };

    public void Dispose() => _reader.Dispose();
}
