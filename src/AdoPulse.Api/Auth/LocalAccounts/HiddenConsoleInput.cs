using System.Text;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// Reads a line from the terminal without echoing it, for typing a password into create-admin.
/// Used only when standard input is a terminal; piped input is read as is.
/// </summary>
public sealed class HiddenConsoleInput : TextReader
{
    public override string? ReadLine()
    {
        var line = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    return line.ToString();
                case ConsoleKey.Backspace:
                    if (line.Length > 0)
                    {
                        line.Length--;
                    }
                    break;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        line.Append(key.KeyChar);
                    }
                    break;
            }
        }
    }

    public override Task<string?> ReadLineAsync() => Task.FromResult(ReadLine());
}
