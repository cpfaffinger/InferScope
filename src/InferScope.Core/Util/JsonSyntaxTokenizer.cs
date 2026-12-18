namespace InferScope.Core.Util;

public enum JsonTokenKind
{
    Whitespace,
    Punctuation,
    PropertyName,
    String,
    Number,
    Literal,
    Other,
}

public readonly record struct JsonToken(JsonTokenKind Kind, string Text);

/// <summary>Lightweight, error-tolerant tokenizer for syntax highlighting of JSON text.</summary>
public static class JsonSyntaxTokenizer
{
    public static IReadOnlyList<JsonToken> Tokenize(string? text)
    {
        var tokens = new List<JsonToken>();
        if (string.IsNullOrEmpty(text))
        {
            return tokens;
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                var start = i;
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }

                tokens.Add(new JsonToken(JsonTokenKind.Whitespace, text[start..i]));
            }
            else if (c is '{' or '}' or '[' or ']' or ':' or ',')
            {
                tokens.Add(new JsonToken(JsonTokenKind.Punctuation, c.ToString()));
                i++;
            }
            else if (c == '"')
            {
                var start = i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (text[i] == '"')
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                i = Math.Min(i, text.Length);
                var kind = IsFollowedByColon(text, i) ? JsonTokenKind.PropertyName : JsonTokenKind.String;
                tokens.Add(new JsonToken(kind, text[start..i]));
            }
            else if (c == '-' || char.IsAsciiDigit(c))
            {
                var start = i++;
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] is '.' or 'e' or 'E' or '+' or '-'))
                {
                    i++;
                }

                tokens.Add(new JsonToken(JsonTokenKind.Number, text[start..i]));
            }
            else if (char.IsAsciiLetter(c))
            {
                var start = i;
                while (i < text.Length && char.IsAsciiLetter(text[i]))
                {
                    i++;
                }

                var word = text[start..i];
                tokens.Add(new JsonToken(word is "true" or "false" or "null" ? JsonTokenKind.Literal : JsonTokenKind.Other, word));
            }
            else
            {
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '[' or ']' or ':' or ',' or '"'))
                {
                    i++;
                }

                if (i == start)
                {
                    i++;
                }

                tokens.Add(new JsonToken(JsonTokenKind.Other, text[start..i]));
            }
        }

        return tokens;
    }

    private static bool IsFollowedByColon(string text, int index)
    {
        for (var j = index; j < text.Length; j++)
        {
            if (char.IsWhiteSpace(text[j]))
            {
                continue;
            }

            return text[j] == ':';
        }

        return false;
    }
}
