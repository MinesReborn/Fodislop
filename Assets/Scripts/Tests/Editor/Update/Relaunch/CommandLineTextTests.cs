#nullable enable

using Kern.Update;
using NUnit.Framework;

namespace Kern.Tests.Update;

// Кавычки в командной строке перезапуска: клиент возвращается с теми же
// аргументами, с которыми работал до обновления, — пробел в пути к игре или
// обратная черта на конце аргумента не должны развалить строку.
public sealed class CommandLineTextTests
{
    [Test]
    public void Build_SeparatesArgumentsWithSpaces()
    {
        string commandLine = CommandLineText.Build(new[] { @"C:\Game\Kern.exe", "-screen-fullscreen", "0" });

        Assert.That(commandLine, Is.EqualTo("\"C:\\Game\\Kern.exe\" \"-screen-fullscreen\" \"0\""));
    }

    [Test]
    public void Quote_WrapsPathWithSpaces()
    {
        Assert.That(CommandLineText.Quote(@"C:\Game Dir\Kern.exe"), Is.EqualTo("\"C:\\Game Dir\\Kern.exe\""));
    }

    [Test]
    public void Quote_DoublesBackslashesBeforeClosingQuote()
    {
        Assert.That(CommandLineText.Quote(@"C:\Game Dir\"), Is.EqualTo("\"C:\\Game Dir\\\\\""));
    }

    [Test]
    public void Quote_EscapesEmbeddedQuote()
    {
        string expected = "\"a" + new string('\\', 3) + "\"b\"";

        Assert.That(CommandLineText.Quote(@"a\""b"), Is.EqualTo(expected));
    }

    [Test]
    public void Quote_EmptyArgument_IsPairOfQuotes()
    {
        Assert.That(CommandLineText.Quote(string.Empty), Is.EqualTo("\"\""));
    }
}
