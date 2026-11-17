using System.Globalization;

namespace AdoPulse.MockAdo.Wiql;

/// <summary>
/// Parses the mock's WIQL subset (docs/MOCK-ADO.md) from untrusted input. Anything outside the subset is
/// rejected with a message, never evaluated some other way:
/// <code>
/// SELECT field [, field ...] FROM WorkItems
/// [WHERE condition [AND condition ...]]
/// [ORDER BY field [ASC|DESC] [, field [ASC|DESC] ...]]
/// </code>
/// Keywords are case-insensitive, as WIQL is. Fields are reference names, in brackets or bare.
/// Strings take single or double quotes; a quote is escaped by doubling it.
/// </summary>
public static class WiqlParser
{
    /// <summary>Microsoft Learn: "Query length: 32,000 characters" (work tracking limits).</summary>
    public const int MaxQueryLength = 32_000;

    public const int MaxDaysBeforeToday = 36_500;

    private static readonly string[] _dateFormats = BuildDateFormats();

    // Real WIQL words outside the subset, named in the error so the caller knows why.
    private static readonly HashSet<string> _unsupportedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "OR", "NOT", "EVER", "WAS", "ASOF", "MODE", "CONTAINS", "UNDER", "GROUP", "WORDS", "ISEMPTY",
    };

    public static WiqlParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new(null, "The query is empty.");
        }
        if (text.Length > MaxQueryLength)
        {
            return new(null, $"The query is {text.Length.ToString(CultureInfo.InvariantCulture)} characters long; the limit is {MaxQueryLength.ToString(CultureInfo.InvariantCulture)}.");
        }

        try
        {
            return new(new Parser(Tokenizer.Read(text)).ParseQuery(), null);
        }
        catch (WiqlSyntaxException error)
        {
            return new(null, error.Message);
        }
    }

    private static string[] BuildDateFormats()
    {
        string[] times = ["", "'T'HH':'mm", "'T'HH':'mm':'ss", "'T'HH':'mm':'ss.FFFFFFF", " HH':'mm", " HH':'mm':'ss", " HH':'mm':'ss.FFFFFFF"];
        string[] zones = ["", "'Z'", "zzz"];
        string[] noZone = [""];
        return [.. times.SelectMany(time => (time.Length == 0 ? noZone : zones).Select(zone => $"yyyy'-'MM'-'dd{time}{zone}"))];
    }

    private sealed class WiqlSyntaxException(string message) : Exception(message);

    private enum TokenKind
    {
        Word,
        Field,
        String,
        Number,
        Macro,
        Symbol,
        End,
    }

    private readonly record struct Token(TokenKind Kind, string Text, int Position)
    {
        public bool Is(TokenKind kind, string text) =>
            Kind == kind && Text.Equals(text, StringComparison.OrdinalIgnoreCase);

        public string Describe() => Kind switch
        {
            TokenKind.End => "the end of the query",
            TokenKind.String => $"the string '{Text}' at position {Position.ToString(CultureInfo.InvariantCulture)}",
            TokenKind.Field => $"[{Text}] at position {Position.ToString(CultureInfo.InvariantCulture)}",
            _ => $"'{Text}' at position {Position.ToString(CultureInfo.InvariantCulture)}",
        };
    }

    private static class Tokenizer
    {
        public static List<Token> Read(string text)
        {
            var tokens = new List<Token>();
            var index = 0;
            while (index < text.Length)
            {
                var c = text[index];
                if (char.IsWhiteSpace(c))
                {
                    index++;
                }
                else if (c == '[')
                {
                    var end = text.IndexOf(']', index + 1);
                    if (end < 0)
                    {
                        throw Error($"The field name starting at position {Position(index)} has no closing ']'.");
                    }
                    var name = text[(index + 1)..end].Trim();
                    if (name.Length == 0)
                    {
                        throw Error($"The field name at position {Position(index)} is empty.");
                    }
                    tokens.Add(new(TokenKind.Field, name, index + 1));
                    index = end + 1;
                }
                else if (c is '\'' or '"')
                {
                    index = ReadString(text, index, tokens);
                }
                else if (char.IsAsciiDigit(c))
                {
                    var start = index;
                    while (index < text.Length && char.IsAsciiDigit(text[index]))
                    {
                        index++;
                    }
                    tokens.Add(new(TokenKind.Number, text[start..index], start + 1));
                }
                else if (c == '@' || IsWordStart(c))
                {
                    var start = index;
                    index++;
                    while (index < text.Length && IsWordPart(text[index]))
                    {
                        index++;
                    }
                    var word = text[start..index];
                    if (c == '@' && word.Length == 1)
                    {
                        throw Error($"'@' at position {Position(start)} is not followed by a macro name.");
                    }
                    tokens.Add(new(c == '@' ? TokenKind.Macro : TokenKind.Word, word, start + 1));
                }
                else
                {
                    index = ReadSymbol(text, index, tokens);
                }
            }
            tokens.Add(new(TokenKind.End, "", text.Length + 1));
            return tokens;
        }

        private static int ReadString(string text, int index, List<Token> tokens)
        {
            var quote = text[index];
            var start = index;
            var value = new System.Text.StringBuilder();
            index++;
            while (true)
            {
                if (index >= text.Length)
                {
                    throw Error($"The string starting at position {Position(start)} has no closing quote.");
                }
                if (text[index] == quote)
                {
                    if (index + 1 < text.Length && text[index + 1] == quote)
                    {
                        value.Append(quote);
                        index += 2;
                        continue;
                    }
                    tokens.Add(new(TokenKind.String, value.ToString(), start + 1));
                    return index + 1;
                }
                value.Append(text[index]);
                index++;
            }
        }

        private static int ReadSymbol(string text, int index, List<Token> tokens)
        {
            var two = index + 1 < text.Length ? text.Substring(index, 2) : "";
            if (two is "<>" or "<=" or ">=")
            {
                tokens.Add(new(TokenKind.Symbol, two, index + 1));
                return index + 2;
            }
            var c = text[index];
            if (c is '=' or '<' or '>' or '(' or ')' or ',' or '-' or '+')
            {
                tokens.Add(new(TokenKind.Symbol, text[index..(index + 1)], index + 1));
                return index + 1;
            }
            throw Error($"The character '{c}' at position {Position(index)} is not supported.");
        }

        private static bool IsWordStart(char c) => char.IsAsciiLetter(c) || c == '_';

        private static bool IsWordPart(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.';

        private static string Position(int index) => (index + 1).ToString(CultureInfo.InvariantCulture);
    }

    private sealed class Parser(List<Token> tokens)
    {
        private int _next;

        private Token Current => tokens[_next];

        public WiqlQuery ParseQuery()
        {
            Expect("SELECT");
            var columns = new List<WorkItemField> { ReadField("SELECT") };
            while (TrySymbol(","))
            {
                columns.Add(ReadField("SELECT"));
            }

            Expect("FROM");
            if (Current.Is(TokenKind.Word, "WorkItemLinks"))
            {
                throw Error("FROM WorkItemLinks (link queries) is outside the supported subset; use FROM WorkItems.");
            }
            Expect("WorkItems");

            var conditions = new List<WiqlCondition>();
            if (TryWord("WHERE"))
            {
                conditions.Add(ReadCondition());
                while (TryWord("AND"))
                {
                    conditions.Add(ReadCondition());
                }
            }

            var orderBy = new List<WiqlSort>();
            if (TryWord("ORDER"))
            {
                Expect("BY");
                orderBy.Add(ReadSort());
                while (TrySymbol(","))
                {
                    orderBy.Add(ReadSort());
                }
            }

            if (Current.Kind != TokenKind.End)
            {
                RejectUnsupportedWord(Current);
                throw Unexpected("the end of the query");
            }
            return new WiqlQuery(columns, conditions, orderBy);
        }

        private WiqlSort ReadSort()
        {
            var field = ReadField("ORDER BY");
            if (TryWord("DESC"))
            {
                return new WiqlSort(field, Descending: true);
            }
            TryWord("ASC");
            return new WiqlSort(field, Descending: false);
        }

        private WiqlCondition ReadCondition()
        {
            if (Current.Is(TokenKind.Symbol, "("))
            {
                throw Error($"Parentheses (at position {Current.Position.ToString(CultureInfo.InvariantCulture)}) are outside the supported subset; join conditions with AND only.");
            }

            var field = ReadField("WHERE");
            if (!WorkItemFields.Filterable.Contains(field.ReferenceName))
            {
                throw Error($"The field [{field.ReferenceName}] can't be used in WHERE. Supported: {string.Join(", ", WorkItemFields.Filterable.Order(StringComparer.Ordinal))}.");
            }

            var op = ReadOperator();
            if (op != WiqlOperator.In)
            {
                return new WiqlCondition(field, op, [ReadValue(field)]);
            }

            ExpectSymbol("(");
            var values = new List<WiqlValue> { ReadValue(field) };
            while (TrySymbol(","))
            {
                values.Add(ReadValue(field));
            }
            ExpectSymbol(")");
            return new WiqlCondition(field, op, values);
        }

        private WiqlOperator ReadOperator()
        {
            var token = Current;
            WiqlOperator? op = token.Kind switch
            {
                TokenKind.Symbol => token.Text switch
                {
                    "=" => WiqlOperator.Equal,
                    "<>" => WiqlOperator.NotEqual,
                    ">" => WiqlOperator.GreaterThan,
                    ">=" => WiqlOperator.GreaterThanOrEqual,
                    "<" => WiqlOperator.LessThan,
                    "<=" => WiqlOperator.LessThanOrEqual,
                    _ => null,
                },
                TokenKind.Word when token.Is(TokenKind.Word, "IN") => WiqlOperator.In,
                _ => null,
            };
            if (op is null)
            {
                RejectUnsupportedWord(token);
                throw Unexpected("an operator (=, <>, >, >=, <, <=, IN)");
            }
            _next++;
            return op.Value;
        }

        private WiqlValue ReadValue(WorkItemField field)
        {
            var token = Current;
            _next++;
            switch (token.Kind)
            {
                case TokenKind.String when field.Kind == WiqlFieldKind.Text:
                    return new WiqlValue(WiqlValueKind.Text, Text: token.Text);
                case TokenKind.String when field.Kind == WiqlFieldKind.DateTime:
                    return ParseDate(token);
                case TokenKind.Number when field.Kind == WiqlFieldKind.WholeNumber:
                    return long.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                        ? new WiqlValue(WiqlValueKind.Number, Number: number)
                        : throw Error($"The number {token.Describe()} is too large.");
                case TokenKind.Macro when token.Is(TokenKind.Macro, "@project") && field.ReferenceName == WorkItemFields.TeamProject:
                    return new WiqlValue(WiqlValueKind.Project);
                case TokenKind.Macro when token.Is(TokenKind.Macro, "@today") && field.Kind == WiqlFieldKind.DateTime:
                    return ReadTodayOffset();
                case TokenKind.Macro:
                    throw Error($"The macro {token.Text} at position {token.Position.ToString(CultureInfo.InvariantCulture)} is not supported for [{field.ReferenceName}]. Supported: @project with [System.TeamProject], @today and @today - N with date fields.");
                case TokenKind.End:
                    throw Error($"A value for [{field.ReferenceName}] is missing at the end of the query.");
                default:
                    throw Error($"{Capitalize(token.Describe())} is not a valid value for [{field.ReferenceName}], which is a {Describe(field.Kind)} field.");
            }
        }

        private WiqlValue ReadTodayOffset()
        {
            if (Current.Is(TokenKind.Symbol, "+"))
            {
                throw Error($"@today + N at position {Current.Position.ToString(CultureInfo.InvariantCulture)} is outside the supported subset; use @today or @today - N.");
            }
            if (!TrySymbol("-"))
            {
                return new WiqlValue(WiqlValueKind.Today);
            }

            var token = Current;
            if (token.Kind != TokenKind.Number)
            {
                throw Unexpected("a whole number of days after '@today -'");
            }
            _next++;
            return int.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= MaxDaysBeforeToday
                ? new WiqlValue(WiqlValueKind.Today, DaysBeforeToday: days)
                : throw Error($"@today - {token.Text} is out of range; use at most {MaxDaysBeforeToday.ToString(CultureInfo.InvariantCulture)} days.");
        }

        private static WiqlValue ParseDate(Token token)
        {
            var text = token.Text.Trim();
            if (!DateTimeOffset.TryParseExact(text, _dateFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
            {
                throw Error($"The date '{token.Text}' at position {token.Position.ToString(CultureInfo.InvariantCulture)} is not supported. Use ISO 8601, for example '2026-01-31' or '2026-01-31T13:45:00Z'.");
            }
            return new WiqlValue(WiqlValueKind.Date, Date: date, HasTime: text.Length > 10);
        }

        private WorkItemField ReadField(string clause)
        {
            var token = Current;
            if (token.Kind == TokenKind.Word)
            {
                RejectUnsupportedWord(token);
            }
            if (token.Kind is not (TokenKind.Field or TokenKind.Word) || IsKeyword(token))
            {
                throw Unexpected($"a field name in {clause}");
            }
            _next++;
            var field = WorkItemFields.Find(token.Text);
            if (field is not { InWiql: true })
            {
                var supported = WorkItemFields.All.Where(known => known.InWiql).Select(known => known.ReferenceName);
                throw Error($"The field '{token.Text}' at position {token.Position.ToString(CultureInfo.InvariantCulture)} is not supported. Use a reference name: {string.Join(", ", supported)}.");
            }
            return field;
        }

        private static bool IsKeyword(Token token) =>
            token.Kind == TokenKind.Word
            && token.Text.ToUpperInvariant() is "SELECT" or "FROM" or "WHERE" or "AND" or "ORDER" or "BY" or "ASC" or "DESC" or "IN";

        private static void RejectUnsupportedWord(Token token)
        {
            if (token.Kind == TokenKind.Word && _unsupportedWords.Contains(token.Text))
            {
                throw Error($"{token.Text.ToUpperInvariant()} (at position {token.Position.ToString(CultureInfo.InvariantCulture)}) is outside the supported subset. Join conditions with AND and use =, <>, >, >=, <, <=, or IN.");
            }
        }

        private void Expect(string word)
        {
            if (!TryWord(word))
            {
                RejectUnsupportedWord(Current);
                throw Unexpected(word);
            }
        }

        private void ExpectSymbol(string symbol)
        {
            if (!TrySymbol(symbol))
            {
                throw Unexpected($"'{symbol}'");
            }
        }

        private bool TryWord(string word)
        {
            if (!Current.Is(TokenKind.Word, word))
            {
                return false;
            }
            _next++;
            return true;
        }

        private bool TrySymbol(string symbol)
        {
            if (!Current.Is(TokenKind.Symbol, symbol))
            {
                return false;
            }
            _next++;
            return true;
        }

        private WiqlSyntaxException Unexpected(string expected) =>
            Error($"Expected {expected} but found {Current.Describe()}.");

        private static string Describe(WiqlFieldKind kind) => kind switch
        {
            WiqlFieldKind.Text => "string",
            WiqlFieldKind.WholeNumber => "whole number",
            _ => "date",
        };

        private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static WiqlSyntaxException Error(string message) => new(message);
}
