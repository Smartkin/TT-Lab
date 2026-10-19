using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Twinsanity.AgentLab;

/// <summary>
/// Splits AgentLab text into tokens, skipping whitespace and // comments
/// </summary>
public class AgentLabLexer : IDisposable
{
    private static readonly Dictionary<string, AgentLabToken> Keywords = MakeKeywords();
    private readonly string _text;
    private readonly StringReader _reader;
    private int _position;
    private int _line = 1;
    private int _lineStart;
    // Only made when the trivia is asked for: the trivia read so far, the tokens given out, and for every token where its
    // leading trivia starts and where its trailing trivia starts among the trivia
    private readonly List<AgentLabTrivia> _trivia;
    private readonly List<AgentLabToken> _tokens;
    private readonly List<int> _triviaBounds;
    private bool _gaveEnd;

    /// <summary>
    /// Lexes the text, skipping its trivia
    /// </summary>
    public AgentLabLexer(string text) : this(text, false)
    {
    }

    /// <summary>
    /// Lexes the text, keeping its trivia (whitespace, ends of lines and comments) for <see cref="ToTokenList"/> when asked
    /// </summary>
    public AgentLabLexer(string text, bool collectTrivia)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        if (collectTrivia)
        {
            _trivia = new List<AgentLabTrivia>();
            _tokens = new List<AgentLabToken>();
            _triviaBounds = new List<int>();
        }
    }

    /// <summary>
    /// Lexes what's left to read of the reader, which the lexer disposes with itself
    /// </summary>
    public AgentLabLexer(StringReader reader) : this(reader.ReadToEnd())
    {
        _reader = reader;
    }

    /// <summary>
    /// Every token of the text with its trivia, which together give back the text
    /// </summary>
    public static AgentLabTokenList Tokenize(string text)
    {
        return new AgentLabLexer(text, true).ToTokenList();
    }

    /// <summary>
    /// Whether the word lexes as an identifier: a letter or underscore, then letters, digits and underscores
    /// </summary>
    public static bool IsIdentifier(string word)
    {
        return !string.IsNullOrEmpty(word) && (char.IsLetter(word[0]) || word[0] == '_') && word.All(character => char.IsLetterOrDigit(character) || character == '_');
    }

    /// <summary>
    /// Whether the word is a keyword or a token type's name, so a name spelled like one is written quoted. The lexer gives such a
    /// word back as that type, eof aside: no word ends the script, so eof is an identifier, quoted all the same
    /// </summary>
    public static bool IsReservedKeyword(string word)
    {
        return IsIdentifier(word) && (Keywords.ContainsKey(word) || Enum.TryParse(word, true, out AgentLabToken.TokenType _));
    }

    private static Dictionary<string, AgentLabToken> MakeKeywords()
    {
        var keywords = new Dictionary<string, AgentLabToken>(StringComparer.Ordinal);
        void Add(string keyword, AgentLabToken.TokenType type = AgentLabToken.TokenType.Identifier)
        {
            // An identifier token takes the type its word names, if any
            keywords.Add(keyword, new AgentLabToken(type, keyword));
        }

        Add("library");
        Add("behaviour");
        Add("state");
        Add("starter");
        Add("assigner");
        Add("interval");
        Add("unknown");
        Add("threshold");
        Add("if");
        Add("const");
        Add("execute");
        Add("true");
        Add("false");
        Add("bool", AgentLabToken.TokenType.BooleanType);
        Add("int", AgentLabToken.TokenType.IntegerType);
        Add("float", AgentLabToken.TokenType.FloatType);
        Add("tfloat", AgentLabToken.TokenType.TaggedFloatType);
        Add("tint", AgentLabToken.TokenType.TaggedIntType);
        Add("tangle", AgentLabToken.TokenType.TaggedAngleType);
        Add("sint", AgentLabToken.TokenType.SignedIntegerType);
        Add("action", AgentLabToken.TokenType.Action);
        Add("condition", AgentLabToken.TokenType.Condition);
        Add("GlobalObjectId");
        Add("Priority");
        Add("GraphPriority");
        Add("NonBlocking");
        Add("Interrupting");
        Add("SkipFirstBody");
        Add("UseObjectSlot");
        Add("ControlPacket");
        Add("GlobalIndex");
        Add("InstanceType");
        Add("settings");
        Add("data");
        // A reference's special values: written bare they're the value the game reads as nothing or as every one, so a name spelled
        // like one is written quoted
        Add("none");
        Add("any");
        return keywords;
    }

    // The characters of the operators, brackets, punctuation and quotes, tokens of their own: a number ends at them (and at whitespace),
    // a word at any character that isn't a word's
    private static bool IsReserved(char character)
    {
        return character is '/' or '*' or '!' or '[' or ']' or '{' or '}' or '(' or ')' or '+' or '-' or '=' or ';' or ':' or ',' or '>' or '<'
            or '"' or '\'' or '~';
    }

    // What a word is made of, the characters of an identifier
    private static bool IsWordCharacter(char character)
    {
        return char.IsLetterOrDigit(character) || character == '_';
    }

    /// <summary>
    /// Whether the token at <paramref name="offset"/> of the text is a character no token is made of (<c>@</c>, <c>#</c>, <c>.</c> outside
    /// a number, ...): the lexer gives it as an <see cref="AgentLabToken.TokenType.Undefined"/> token of its own, which no rule takes,
    /// so a parse stops at it
    /// </summary>
    public static bool IsUnknownCharacterAt(string text, int offset)
    {
        if (text == null || offset < 0 || offset >= text.Length)
        {
            return false;
        }

        var character = text[offset];
        return !char.IsWhiteSpace(character) && !IsReserved(character) && !IsWordCharacter(character);
    }

    // The error a parse stopped at a character no token is made of with, naming the character: no rule takes one, so wherever the
    // parse stops at it it's the character that's wrong, the parser only says which token it expected there
    internal static AgentLabSyntaxException UnknownCharacterError(string text, AgentLabSyntaxException parseError)
    {
        var character = text.Substring(parseError.Offset, parseError.Length);
        var token = new AgentLabToken(AgentLabToken.TokenType.Undefined, character).WithPosition(parseError.Line, parseError.Column).WithSpan(parseError.Offset, parseError.Length);
        return new AgentLabSyntaxException($"Unknown character {Describe(character)}", token, parseError);
    }

    // A character as it's written, or its code point when it shows as nothing (a control or format character, a lone surrogate)
    private static string Describe(string character)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(character, 0);
        if (category is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
        {
            return $"'{character}'";
        }

        var codePoint = character.Length == 2 && char.IsSurrogatePair(character[0], character[1]) ? char.ConvertToUtf32(character[0], character[1]) : character[0];
        return $"U+{codePoint:X4}";
    }

    /// <summary>
    /// The next token, the end of the text once everything is read
    /// </summary>
    public AgentLabToken GetNextToken()
    {
        SkipTrivia();
        var start = _position;
        var line = _line;
        var column = start - _lineStart + 1;
        var isEnd = start == _text.Length;
        var token = isEnd ? new AgentLabToken(AgentLabToken.TokenType.Eof, null) : ReadToken();
        token = token.WithPosition(line, column).WithSpan(start, _position - start);
        Record(token, isEnd);
        return token;
    }

    /// <summary>
    /// Reads the rest of the text and gives every token of it with its trivia, for a lexer that collects trivia
    /// </summary>
    public AgentLabTokenList ToTokenList()
    {
        if (_tokens == null)
        {
            throw new InvalidOperationException("The lexer was made without collecting trivia");
        }

        while (!_gaveEnd)
        {
            GetNextToken();
        }

        // The end's trailing trivia is empty: nothing is read after it
        var bounds = new int[_triviaBounds.Count + 1];
        _triviaBounds.CopyTo(bounds);
        bounds[^1] = _trivia.Count;
        return new AgentLabTokenList(_text, _tokens.ToArray(), _trivia.ToArray(), bounds);
    }

    // A token's trailing trivia is what follows it on its line, through the end of the line, the next token's leading trivia
    // the rest before it (Roslyn's rule), so the end of the text carries what's after the last line with a token
    private void Record(AgentLabToken token, bool isEnd)
    {
        if (_tokens == null || _gaveEnd)
        {
            return;
        }

        if (_tokens.Count == 0)
        {
            _triviaBounds.Add(0);
        }
        else
        {
            var split = _triviaBounds[^1];
            while (split < _trivia.Count && _trivia[split].Kind != AgentLabTrivia.TriviaKind.EndOfLine)
            {
                split++;
            }

            _triviaBounds.Add(split < _trivia.Count ? split + 1 : split);
        }

        _triviaBounds.Add(_trivia.Count);
        _tokens.Add(token);
        _gaveEnd = isEnd;
    }

    private char CharAt(int position)
    {
        return position < _text.Length ? _text[position] : '\0';
    }

    private bool IsEndOfLine(int position)
    {
        return CharAt(position) == '\n' || (CharAt(position) == '\r' && CharAt(position + 1) == '\n');
    }

    // Lines count from 1 after every \n, columns from 1 after it, a \r taking a column like any other character
    private void PassLines(int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            if (_text[i] == '\n')
            {
                _line++;
                _lineStart = i + 1;
            }
        }
    }

    private void SkipTrivia()
    {
        while (_position < _text.Length)
        {
            var start = _position;
            var character = _text[start];
            AgentLabTrivia.TriviaKind kind;
            if (IsEndOfLine(start))
            {
                _position += character == '\r' ? 2 : 1;
                PassLines(start, _position);
                kind = AgentLabTrivia.TriviaKind.EndOfLine;
            }
            else if (char.IsWhiteSpace(character))
            {
                // A \r on its own is whitespace like the lexer always took it, only \n starts a line
                do
                {
                    _position++;
                }
                while (_position < _text.Length && char.IsWhiteSpace(_text[_position]) && !IsEndOfLine(_position));

                kind = AgentLabTrivia.TriviaKind.Whitespace;
            }
            else if (character == '/' && CharAt(start + 1) == '/')
            {
                var end = _text.IndexOf('\n', start);
                if (end < 0)
                {
                    end = _text.Length;
                }
                else if (_text[end - 1] == '\r')
                {
                    end--;
                }

                _position = end;
                kind = AgentLabTrivia.TriviaKind.Comment;
            }
            else
            {
                return;
            }

            _trivia?.Add(new AgentLabTrivia(kind, start, _position - start));
        }
    }

    private AgentLabToken ReadToken()
    {
        var character = _text[_position];
        if (char.IsAsciiDigit(character))
        {
            return ReadNumber();
        }

        if (character is '"' or '\'')
        {
            return ReadString(character);
        }

        if ((character is '=' or '>' or '<') && CharAt(_position + 1) == '=')
        {
            _position += 2;
            return character switch
            {
                '=' => new AgentLabToken(AgentLabToken.TokenType.Equality, "=="),
                '>' => new AgentLabToken(AgentLabToken.TokenType.GreaterEqual, ">="),
                _ => new AgentLabToken(AgentLabToken.TokenType.LessEqual, "<=")
            };
        }

        var type = character switch
        {
            '>' => AgentLabToken.TokenType.Greater,
            '<' => AgentLabToken.TokenType.Less,
            ',' => AgentLabToken.TokenType.Comma,
            ':' => AgentLabToken.TokenType.Colon,
            ';' => AgentLabToken.TokenType.Semicolon,
            '!' => AgentLabToken.TokenType.Not,
            '=' => AgentLabToken.TokenType.Assign,
            '[' => AgentLabToken.TokenType.AttributeOpen,
            ']' => AgentLabToken.TokenType.AttributeClose,
            '+' => AgentLabToken.TokenType.AddOperator,
            '-' => AgentLabToken.TokenType.SubtractOperator,
            '*' => AgentLabToken.TokenType.MultiplyOperator,
            '/' => AgentLabToken.TokenType.DivideOperator,
            '(' => AgentLabToken.TokenType.LeftParen,
            ')' => AgentLabToken.TokenType.RightParen,
            '{' => AgentLabToken.TokenType.OpenBracket,
            '}' => AgentLabToken.TokenType.CloseBracket,
            '~' => AgentLabToken.TokenType.Tilde,
            _ => AgentLabToken.TokenType.Identifier
        };

        if (type != AgentLabToken.TokenType.Identifier)
        {
            _position++;
            return new AgentLabToken(type, character);
        }

        var start = _position;
        if (!IsWordCharacter(character))
        {
            // A character no token is made of is one of its own the parser stops at, it used to go into a word with what was around it
            // (X(@) gave the command a const named @). A character past the BMP is its two halves
            _position += char.IsHighSurrogate(character) && char.IsLowSurrogate(CharAt(_position + 1)) ? 2 : 1;
            return new AgentLabToken(AgentLabToken.TokenType.Undefined, _text.Substring(start, _position - start));
        }

        while (_position < _text.Length && IsWordCharacter(_text[_position]))
        {
            _position++;
        }

        var word = _text.Substring(start, _position - start);
        return Keywords.TryGetValue(word, out var keyword) ? keyword : new AgentLabToken(AgentLabToken.TokenType.Identifier, word);
    }

    private void SkipWord()
    {
        while (_position < _text.Length && !char.IsWhiteSpace(_text[_position]) && !IsReserved(_text[_position]))
        {
            _position++;
        }
    }

    // A string runs to its closing quote, over lines too, or to the end of the text
    private AgentLabToken ReadString(char quote)
    {
        var contentStart = _position + 1;
        var contentEnd = _text.IndexOf(quote, contentStart);
        if (contentEnd < 0)
        {
            contentEnd = _text.Length;
        }

        PassLines(contentStart, contentEnd);
        _position = Math.Min(contentEnd + 1, _text.Length);
        return new AgentLabToken(AgentLabToken.TokenType.String, _text.Substring(contentStart, contentEnd - contentStart));
    }

    private AgentLabToken ReadNumber()
    {
        var start = _position;
        SkipWord();
        var isHex = _position - start >= 2 && _text[start] == '0' && _text[start + 1] == 'x';
        // Floats like 1E+30 have their exponent's sign after the e. A - goes into the number after anything
        var next = CharAt(_position);
        if (next == '-' || (next == '+' && !isHex && (_text[_position - 1] is 'e' or 'E')))
        {
            _position++;
            SkipWord();
        }

        var lexeme = _text.Substring(start, _position - start);
        if (lexeme.Contains('.') || (!isHex && (lexeme.Contains('e') || lexeme.Contains('E'))))
        {
            if (float.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                return new AgentLabToken(AgentLabToken.TokenType.FloatingPoint, value);
            }
        }
        else if (isHex)
        {
            if (int.TryParse(lexeme.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits))
            {
                return new AgentLabToken(AgentLabToken.TokenType.Integer, bits).AsHexLiteral();
            }
        }
        else if (int.TryParse(lexeme, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            return new AgentLabToken(AgentLabToken.TokenType.Integer, value);
        }

        // Kept whole for the parser to report, it used to be dropped for what came after it
        return new AgentLabToken(AgentLabToken.TokenType.Undefined, lexeme).AsInvalidNumber();
    }

    /// <summary>
    /// Disposes the reader the lexer was made with
    /// </summary>
    public void Dispose()
    {
        _reader?.Dispose();
    }
}
