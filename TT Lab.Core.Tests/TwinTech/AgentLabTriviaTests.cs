using System.Text;
using Twinsanity.AgentLab;
using TokenType = Twinsanity.AgentLab.AgentLabToken.TokenType;
using TriviaKind = Twinsanity.AgentLab.AgentLabTrivia.TriviaKind;

namespace TT_Lab.Tests.TwinTech;

public class AgentLabTriviaTests
{
    private const string Script =
        "// What the behaviour does\n" +
        "[StartFrom(State_0)]\n" +
        "[Priority(1)] // the starter's\n" +
        "behaviour TEST_BEHAVIOUR {   \n" +
        "\n" +
        "   // Waits\n" +
        "   state State_0(\"res://a//b\") {\n" +
        "      if Else() > 0.5 {\n" +
        "         window = 0x1F;\n" +
        "         SetShadow({}, -30.0, 1E+30, 0x41200004); // shadow\n" +
        "         execute State_0;\n" +
        "      }\n" +
        "   }\n" +
        "}\n" +
        "\n" +
        "// The end\n";

    public static TheoryData<string> Texts => new()
    {
        "",
        "\n",
        "\r\n",
        "   ",
        "// Only a comment",
        "// Only comments\n\n// and blank lines\n",
        "// Comment at the start\nbehaviour A {}",
        "behaviour A {} // Comment at the end",
        "behaviour A { // inline\n}",
        Script,
        Script.Replace("\n", "\r\n"),
        Script.Replace("   ", "\t"),
        "a\r\rb\r\n\r\n\rc\r",
        "a // c\r\n",
        "a // c\r",
        "a\u00A0b\u2028c\u0085d\fe\vf",
        "state S(\"// not a comment\") {}",
        "state S('// not a comment either')",
        "state S(\"never closed",
        "state S('never closed\nover lines\r\nto the end",
        "\"",
        "Foo(99999999999);",
        "Foo(1.2.3, 0x, 0xFFFFFFFFF, 12abc, 1e5e5, 5-3, 0X1F);",
        "99999999999",
        "a//b\n//c\n//\n// \n",
        "x/y*z==w>=v<=u!t~s",
        "state EOF { }",
        "SetShadow({}, 1.0, 10.0, 0); EOF Bar();",
        "eof x",
        "Foo({Eof = 1}); Bar();",
        "a eOf\neof // eof\n",
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void TokensAndTriviaGiveBackTheText(string text)
    {
        var list = AgentLabLexer.Tokenize(text);

        Assert.Equal(text, Rebuild(list));
        AssertWellFormed(list);
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void TheParsersTokensAreTheSameWithTrivia(string text)
    {
        Assert.Equal(TokensOf(new AgentLabLexer(text)), AgentLabLexer.Tokenize(text).Tokens.Select(Describe));
    }

    // Roslyn's rule: a token's trailing trivia is what follows it on its line through the end of the line, its leading trivia the rest
    [Fact]
    public void TrailingTriviaEndsWithItsLine()
    {
        var list = AgentLabLexer.Tokenize(Script);

        Assert.Equal(["// What the behaviour does", "\n"], TriviaTexts(list, list.LeadingTrivia(0)));
        var priorityClose = IndexOf(list, "]", 1);
        Assert.Equal([" ", "// the starter's", "\n"], TriviaTexts(list, list.TrailingTrivia(priorityClose)));
        var behaviourOpen = IndexOf(list, "{");
        Assert.Equal(["   ", "\n"], TriviaTexts(list, list.TrailingTrivia(behaviourOpen)));
        var state = IndexOf(list, "state");
        Assert.Equal(["\n", "   ", "// Waits", "\n", "   "], TriviaTexts(list, list.LeadingTrivia(state)));
        var shadowEnd = IndexOf(list, ";", 1);
        Assert.Equal([" ", "// shadow", "\n"], TriviaTexts(list, list.TrailingTrivia(shadowEnd)));
        Assert.Equal(["         "], TriviaTexts(list, list.LeadingTrivia(shadowEnd + 1)));
        Assert.Equal([" "], TriviaTexts(list, list.TrailingTrivia(state)));
        Assert.Empty(list.LeadingTrivia(state + 1).ToArray());
    }

    [Fact]
    public void TheEndOfTheScriptCarriesItsTail()
    {
        var list = AgentLabLexer.Tokenize(Script);
        var end = list.Tokens.Count - 1;

        Assert.Equal(TokenType.Eof, list.Tokens[end].Type);
        Assert.Equal((Script.Length, 0), (list.Tokens[end].Start, list.Tokens[end].Length));
        Assert.Equal(["\n"], TriviaTexts(list, list.TrailingTrivia(end - 1)));
        Assert.Equal(["\n", "// The end", "\n"], TriviaTexts(list, list.LeadingTrivia(end)));
        Assert.Empty(list.TrailingTrivia(end).ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("// Nothing but a comment\r\n\r\n   // and another")]
    public void AScriptWithoutTokensIsTheEndsLeadingTrivia(string text)
    {
        var list = AgentLabLexer.Tokenize(text);

        Assert.Equal(TokenType.Eof, Assert.Single(list.Tokens).Type);
        Assert.Equal(text, string.Concat(TriviaTexts(list, list.LeadingTrivia(0))));
        Assert.Empty(list.TrailingTrivia(0).ToArray());
    }

    [Fact]
    public void TriviaIsWhitespaceEndsOfLinesAndComments()
    {
        var list = AgentLabLexer.Tokenize("a \t// c\r\n\r\n \rb // d\n");

        Assert.Equal([(TriviaKind.Whitespace, " \t"), (TriviaKind.Comment, "// c"), (TriviaKind.EndOfLine, "\r\n")], Trivia(list, list.TrailingTrivia(0)));
        Assert.Equal([(TriviaKind.EndOfLine, "\r\n"), (TriviaKind.Whitespace, " \r")], Trivia(list, list.LeadingTrivia(1)));
        Assert.Equal([(TriviaKind.Whitespace, " "), (TriviaKind.Comment, "// d"), (TriviaKind.EndOfLine, "\n")], Trivia(list, list.TrailingTrivia(1)));
    }

    [Fact]
    public void TokensKnowWhereTheyAreInTheScript()
    {
        const string text = "[Priority(1)]\r\nstate S(\"a\\b\") { if X(0x1F) >= -1.5E+3 { 'c' == d; } }";
        var list = AgentLabLexer.Tokenize(text);

        Assert.Equal(["[", "Priority", "(", "1", ")", "]", "state", "S", "(", "\"a\\b\"", ")", "{", "if", "X", "(", "0x1F", ")", ">=", "-", "1.5E+3", "{", "'c'", "==", "d", ";", "}", "}", ""],
            list.Tokens.Select(token => list.GetText(token)));
        foreach (var token in list.Tokens)
        {
            Assert.Equal(token.Start + token.Length, token.End);
        }

        var stringToken = list.Tokens[9];
        Assert.Equal((TokenType.String, "a\\b", 23, 5), (stringToken.Type, stringToken.ToString(), stringToken.Start, stringToken.Length));
        Assert.Equal((2, 9), (stringToken.Line, stringToken.Column));
        Assert.True(list.Tokens[15].IsHexLiteral);
    }

    [Fact]
    public void LinesFollowStringsOverLinesAndEndsOfLines()
    {
        using var lexer = new AgentLabLexer("a \"b\nc\" d\r\n\re\n  'f\r\n\r\ng' h");
        var tokens = new List<string>();
        for (var token = lexer.GetNextToken(); tokens.Count == 0 || !tokens[^1].StartsWith("Eof"); token = lexer.GetNextToken())
        {
            tokens.Add($"{token.Type} {token} {token.Line}:{token.Column}");
        }

        Assert.Equal(["Identifier a 1:1", "String b\nc 1:3", "Identifier d 2:4", "Identifier e 3:2", "String f\r\n\r\ng 4:3", "Identifier h 6:4", "Eof  6:5"], tokens);
    }

    [Fact]
    public void CommentsInARowAreSkipped()
    {
        var text = string.Concat(Enumerable.Repeat("// a comment line\n", 200_000)) + "behaviour";
        using var lexer = new AgentLabLexer(text);

        var token = lexer.GetNextToken();

        Assert.Equal((TokenType.Behaviour, 200_001, 1, text.Length - 9), (token.Type, token.Line, token.Column, token.Start));
        Assert.Equal(TokenType.Eof, lexer.GetNextToken().Type);
    }

    [Theory]
    [InlineData("99999999999")]
    [InlineData("1.2.3")]
    [InlineData("0x")]
    [InlineData("0xFFFFFFFFF")]
    [InlineData("12abc")]
    [InlineData("1e5e5")]
    [InlineData("5-3")]
    [InlineData("0X1F")]
    public void NumbersThatDontReadStayInTheText(string number)
    {
        var list = AgentLabLexer.Tokenize($"Foo({number});");

        var token = list.Tokens[2];
        Assert.Equal((TokenType.Undefined, number, number), (token.Type, token.ToString(), list.GetText(token)));
        Assert.Equal((4, 1, 5), (token.Start, token.Line, token.Column));
        Assert.Equal([TokenType.Identifier, TokenType.LeftParen, TokenType.Undefined, TokenType.RightParen, TokenType.Semicolon, TokenType.Eof], list.Tokens.Select(t => t.Type));
    }

    [Fact]
    public void ThePlaceOfANumberThatDoesntReadIsTheError()
    {
        var script = "[StartFrom(State_0)]\n[Priority(1)]\nbehaviour TEST_BEHAVIOUR {\n   state State_0() {\n      if Else() > 0.5 {\n         SetShadow({}, 99999999999, 10.0, 0x41200004);\n      }\n   }\n}\n";

        var status = AgentLabCompiler.Check(script, "ActionDefinitionsPs2.lab");

        Assert.True(status.IsError);
        Assert.Equal((6, 24), (status.Line, status.Column));
        Assert.Contains("Invalid number 99999999999", status.Message);
        Assert.Contains("Invalid number 1.2.3", AgentLabCompiler.CheckCommands("SetShadow({}, 1.2.3, 10.0, 0);", "ActionDefinitionsPs2.lab").Message);
    }

    // An identifier spelling a token type's name takes the type, undefined's too, which is no number
    [Fact]
    public void UndefinedIsNoInvalidNumber()
    {
        var status = AgentLabCompiler.CheckCommands("SetShadow({}, undefined, 10.0, 0);", "ActionDefinitionsPs2.lab");

        Assert.True(status.IsError);
        Assert.DoesNotContain("Invalid number", status.Message);
    }

    // An identifier spelling a token type's name takes the type, but eof's, which would end the script in the middle of it
    [Fact]
    public void AWordSpelledLikeTheEndIsAnIdentifier()
    {
        const string text = "state EOF { } eof Eof";
        var list = AgentLabLexer.Tokenize(text);

        Assert.Equal([TokenType.State, TokenType.Identifier, TokenType.OpenBracket, TokenType.CloseBracket, TokenType.Identifier, TokenType.Identifier, TokenType.Eof],
            list.Tokens.Select(token => token.Type));
        Assert.Equal(["EOF", "eof", "Eof"], list.Tokens.Where(token => token.Type == TokenType.Identifier).Select(token => token.ToString()));
        Assert.Equal(text.Length, list.Tokens[^1].Start);
        Assert.True(AgentLabLexer.IsReservedKeyword("eof"));
    }

    // The parser stopped at the word and left out what came after it
    [Fact]
    public void WhatFollowsAWordSpelledLikeTheEndIsRead()
    {
        var garbage = AgentLabCompiler.CheckCommands("SetShadow({}, 1.0, 10.0, 0); EOF garbage((((", "ActionDefinitionsPs2.lab");
        var command = AgentLabCompiler.CheckCommands("SetShadow({}, 1.0, 10.0, 0); Eof();", "ActionDefinitionsPs2.lab");
        var behaviour = AgentLabCompiler.Check(Script + "eof", "ActionDefinitionsPs2.lab");
        const string fields = "Foo({Eof = 1}); Bar();";
        var lexer = new AgentLabLexer(fields, true);
        new AgentLabParser(lexer).ParseCommands();

        Assert.True(garbage.IsError);
        Assert.Equal((1, 34), (garbage.Line, garbage.Column));
        Assert.True(command.IsError);
        Assert.Contains("Eof", command.Message);
        Assert.True(behaviour.IsError);
        Assert.False(AgentLabCompiler.Check(Script, "ActionDefinitionsPs2.lab").IsError);
        Assert.Equal(fields, Rebuild(lexer.ToTokenList()));
    }

    // A parser can read the lexer's tokens while it collects the trivia, which then has the whole script
    [Fact]
    public void TheParsersLexerCanCollectTheTrivia()
    {
        var lexer = new AgentLabLexer(Script, true);
        new AgentLabParser(lexer).Parse();
        var broken = new AgentLabLexer(Script.Replace("execute State_0;", "execute;"), true);
        Assert.Throws<AgentLabSyntaxException>(() => new AgentLabParser(broken).Parse());

        Assert.Equal(Script, Rebuild(lexer.ToTokenList()));
        Assert.Equal(AgentLabLexer.Tokenize(Script).Tokens, lexer.ToTokenList().Tokens);
        Assert.Equal(Script.Replace("execute State_0;", "execute;"), Rebuild(broken.ToTokenList()));
        Assert.Throws<InvalidOperationException>(() => new AgentLabLexer(Script).ToTokenList());
    }

    [Fact]
    public void AReaderIsReadWhole()
    {
        using var reader = new StringReader(Script);

        Assert.Equal(TokensOf(new AgentLabLexer(Script)), TokensOf(new AgentLabLexer(reader)));
    }

    // Made-up text of what the lexer tells apart, in every order
    [Fact]
    public void AnyTextComesBack()
    {
        string[] pieces = ["a", "_b1", "state", "7", "0x1F", "1.5", "e", "E", "+", "-", ".", "x", "\"", "'", "/", "//", "*", "=", ">", "<", "!", "~", "[", "]", "{", "}", "(",
            ")", ";", ":", ",", " ", "\t", "\n", "\r", "\r\n", "\u00A0", "\u2028", "\u00E9", "eof", "EOF"];
        var random = new Random(1234);
        for (var i = 0; i < 3000; i++)
        {
            var text = new StringBuilder();
            for (var length = random.Next(0, 24); length > 0; length--)
            {
                text.Append(pieces[random.Next(pieces.Length)]);
            }

            var list = AgentLabLexer.Tokenize(text.ToString());

            Assert.Equal(text.ToString(), Rebuild(list));
            AssertWellFormed(list);
            Assert.Equal(TokensOf(new AgentLabLexer(text.ToString())), list.Tokens.Select(Describe));
        }
    }

    private static string Rebuild(AgentLabTokenList list)
    {
        var text = new StringBuilder();
        for (var i = 0; i < list.Tokens.Count; i++)
        {
            foreach (var trivia in list.LeadingTrivia(i))
            {
                text.Append(list.GetText(trivia));
            }

            text.Append(list.GetText(list.Tokens[i]));
            foreach (var trivia in list.TrailingTrivia(i))
            {
                text.Append(list.GetText(trivia));
            }
        }

        return text.ToString();
    }

    // Every character once, in order, the trivia of each kind as the rule says and attached as Roslyn attaches it
    private static void AssertWellFormed(AgentLabTokenList list)
    {
        var text = list.Text;
        var position = 0;
        for (var i = 0; i < list.Tokens.Count; i++)
        {
            var leading = list.LeadingTrivia(i).ToArray();
            var trailing = list.TrailingTrivia(i).ToArray();
            if (i > 0 && leading.Length > 0)
            {
                Assert.Equal(TriviaKind.EndOfLine, list.TrailingTrivia(i - 1).ToArray()[^1].Kind);
            }

            foreach (var trivia in leading)
            {
                position = AssertTrivia(list, trivia, position);
            }

            var token = list.Tokens[i];
            Assert.Equal(position, token.Start);
            Assert.True(token.Length > 0 || token.Type == TokenType.Eof, $"Empty {token.Type} token at {token.Start}");
            position = token.End;
            for (var j = 0; j < trailing.Length; j++)
            {
                Assert.True(trailing[j].Kind != TriviaKind.EndOfLine || j == trailing.Length - 1, "An end of line ends the trailing trivia");
                position = AssertTrivia(list, trailing[j], position);
            }
        }

        Assert.Equal(text.Length, position);
        Assert.Equal((TokenType.Eof, text.Length), (list.Tokens[^1].Type, list.Tokens[^1].Start));
        Assert.DoesNotContain(list.Tokens.Take(list.Tokens.Count - 1), token => token.Type == TokenType.Eof);
        Assert.Empty(list.TrailingTrivia(list.Tokens.Count - 1).ToArray());
    }

    private static int AssertTrivia(AgentLabTokenList list, AgentLabTrivia trivia, int position)
    {
        Assert.Equal(position, trivia.Start);
        Assert.True(trivia.Length > 0, $"Empty {trivia.Kind} at {trivia.Start}");
        var text = list.GetText(trivia);
        var next = trivia.End < list.Text.Length ? list.Text[trivia.End] : '\0';
        switch (trivia.Kind)
        {
            case TriviaKind.EndOfLine:
                Assert.Contains(text, new[] { "\n", "\r\n" });
                break;
            case TriviaKind.Whitespace:
                Assert.All(text, character => Assert.True(char.IsWhiteSpace(character) && character != '\n'));
                Assert.False(text[^1] == '\r' && next == '\n', "A \\r\\n is an end of line");
                Assert.False(char.IsWhiteSpace(next) && next != '\n' && !(next == '\r' && trivia.End + 1 < list.Text.Length && list.Text[trivia.End + 1] == '\n'),
                    "Whitespace runs are one trivia");
                break;
            case TriviaKind.Comment:
                Assert.StartsWith("//", text);
                Assert.DoesNotContain('\n', text);
                Assert.True(next is '\0' or '\n' or '\r', "A comment runs to the end of its line");
                break;
        }

        return trivia.End;
    }

    private static string Describe(AgentLabToken token) => $"{token.Type} {token} {token.Line}:{token.Column} {token.Start}+{token.Length}{(token.IsHexLiteral ? " hex" : "")}";

    private static List<string> TokensOf(AgentLabLexer lexer)
    {
        var tokens = new List<string>();
        AgentLabToken token;
        do
        {
            token = lexer.GetNextToken();
            tokens.Add(Describe(token));
        }
        while (token.Type != TokenType.Eof);

        return tokens;
    }

    private static int IndexOf(AgentLabTokenList list, string text, int skip = 0)
    {
        return Enumerable.Range(0, list.Tokens.Count).Where(i => list.GetText(list.Tokens[i]) == text).Skip(skip).First();
    }

    private static List<string> TriviaTexts(AgentLabTokenList list, ReadOnlySpan<AgentLabTrivia> trivia)
    {
        var texts = new List<string>();
        foreach (var piece in trivia)
        {
            texts.Add(list.GetText(piece));
        }

        return texts;
    }

    private static List<(TriviaKind, string)> Trivia(AgentLabTokenList list, ReadOnlySpan<AgentLabTrivia> trivia)
    {
        var pieces = new List<(TriviaKind, string)>();
        foreach (var piece in trivia)
        {
            pieces.Add((piece.Kind, list.GetText(piece)));
        }

        return pieces;
    }
}
