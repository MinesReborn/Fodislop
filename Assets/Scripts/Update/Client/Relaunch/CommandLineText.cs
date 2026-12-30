#nullable enable

using System.Collections.Generic;
using System.Text;

namespace Kern.Update;

// Командная строка по правилам разбора Windows (CommandLineToArgvW): обратная
// черта перед кавычкой экранирует её, а черты перед кавычкой и в конце аргумента
// удваиваются. Путь к игре с пробелом — обычное дело.
internal static class CommandLineText
{
    // internal: проверяется редакторскими тестами.
    internal static string Build(IReadOnlyList<string> arguments)
    {
        var commandLine = new StringBuilder();
        for (int i = 0; i < arguments.Count; i++)
        {
            if (i > 0)
            {
                commandLine.Append(' ');
            }

            commandLine.Append(Quote(arguments[i]));
        }

        return commandLine.ToString();
    }

    // internal: проверяется редакторскими тестами.
    internal static string Quote(string argument)
    {
        var quoted = new StringBuilder();
        quoted.Append('"');
        int backslashes = 0;
        foreach (char character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes);
            quoted.Append(character);
            backslashes = 0;
        }

        quoted.Append('\\', backslashes * 2);
        quoted.Append('"');
        return quoted.ToString();
    }
}
