using System.Text;

namespace WorkshopSweeper.Core.Services;

/// <summary>
/// Small, dependency-free parser for Valve's text KeyValues (VDF) format.
/// Produces nested dictionaries whose keys are case-insensitive.
/// </summary>
public static class VdfParser
{
    public static Dictionary<string, object> ParseFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Parse(reader.ReadToEnd());
    }

    public static Dictionary<string, object> Parse(string text)
    {
        var root = NewObject();
        var stack = new Stack<Dictionary<string, object>>();
        stack.Push(root);
        var scanner = new Scanner(text);

        while (true)
        {
            var token = scanner.Next();
            if (token.Kind == TokenKind.End)
                break;

            if (token.Kind == TokenKind.CloseBrace)
            {
                if (stack.Count == 1)
                    throw new VdfParseException($"Unexpected '}}' at position {token.Position}.");
                stack.Pop();
                continue;
            }

            if (token.Kind != TokenKind.String)
                throw new VdfParseException($"Expected a key at position {token.Position}.");

            var key = token.Value;
            var next = scanner.Next();

            if (next.Kind == TokenKind.OpenBrace)
            {
                var child = NewObject();
                stack.Peek()[key] = child;
                stack.Push(child);
            }
            else if (next.Kind == TokenKind.String)
            {
                stack.Peek()[key] = next.Value;
            }
            else
            {
                throw new VdfParseException($"Expected a value or '{{' after key '{key}' at position {next.Position}.");
            }
        }

        if (stack.Count != 1)
            throw new VdfParseException("Unexpected end of file: a block is not closed.");

        return root;
    }

    public static Dictionary<string, object>? GetObject(Dictionary<string, object> parent, string key)
        => parent.TryGetValue(key, out var value) ? value as Dictionary<string, object> : null;

    public static string? GetString(Dictionary<string, object> parent, string key)
        => parent.TryGetValue(key, out var value) ? value as string : null;

    private static Dictionary<string, object> NewObject() => new(StringComparer.OrdinalIgnoreCase);

    private enum TokenKind { String, OpenBrace, CloseBrace, End }

    private readonly record struct Token(TokenKind Kind, string Value, int Position);

    private sealed class Scanner
    {
        private readonly string _text;
        private int _index;

        public Scanner(string text) => _text = text ?? throw new ArgumentNullException(nameof(text));

        public Token Next()
        {
            SkipTrivia();

            if (_index >= _text.Length)
                return new Token(TokenKind.End, string.Empty, _index);

            var start = _index;
            var c = _text[_index];

            if (c == '{')
            {
                _index++;
                return new Token(TokenKind.OpenBrace, "{", start);
            }

            if (c == '}')
            {
                _index++;
                return new Token(TokenKind.CloseBrace, "}", start);
            }

            if (c == '"')
                return new Token(TokenKind.String, ReadQuoted(), start);

            // Unquoted atom. Valve allows these in a few places; read until whitespace or a brace/quote.
            var begin = _index;
            while (_index < _text.Length)
            {
                var ch = _text[_index];
                if (char.IsWhiteSpace(ch) || ch == '{' || ch == '}' || ch == '"')
                    break;
                _index++;
            }

            if (_index == begin)
            {
                _index++;
                return new Token(TokenKind.String, c.ToString(), start);
            }

            return new Token(TokenKind.String, _text[begin.._index], start);
        }

        private string ReadQuoted()
        {
            _index++; // opening quote
            var sb = new StringBuilder();

            while (_index < _text.Length)
            {
                var c = _text[_index++];
                if (c == '"')
                    return sb.ToString();

                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (_index >= _text.Length)
                {
                    sb.Append('\\');
                    break;
                }

                var escaped = _text[_index++];
                sb.Append(escaped switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '\\' => '\\',
                    '"' => '"',
                    _ => escaped
                });
            }

            throw new VdfParseException($"Unterminated quoted string starting at position {_index - 1}.");
        }

        private void SkipTrivia()
        {
            while (_index < _text.Length)
            {
                var c = _text[_index];

                if (char.IsWhiteSpace(c) || c == '\uFEFF')
                {
                    _index++;
                    continue;
                }

                if (c == '/' && _index + 1 < _text.Length)
                {
                    if (_text[_index + 1] == '/')
                    {
                        _index += 2;
                        while (_index < _text.Length && _text[_index] != '\n' && _text[_index] != '\r')
                            _index++;
                        continue;
                    }

                    if (_text[_index + 1] == '*')
                    {
                        _index += 2;
                        while (_index + 1 < _text.Length && !(_text[_index] == '*' && _text[_index + 1] == '/'))
                            _index++;
                        _index = Math.Min(_text.Length, _index + 2);
                        continue;
                    }
                }

                break;
            }
        }
    }
}

public sealed class VdfParseException : Exception
{
    public VdfParseException(string message) : base(message) { }
}
