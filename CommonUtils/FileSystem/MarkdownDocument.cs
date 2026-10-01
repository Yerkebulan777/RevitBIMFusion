using System.Text;

namespace CommonUtils.FileSystem;

/// <summary>
/// Markdown-файл из преамбулы и секций «## Заголовок». Секция с тем же заголовком заменяется,
/// новая дописывается в конец. «###» и глубже остаются внутри секции.
/// </summary>
public sealed class MarkdownDocument
{
    private const string SectionPrefix = "## ";

    private readonly List<KeyValuePair<string, string>> _sections = [];

    public string Preamble { get; set; } = string.Empty;

    public IReadOnlyList<KeyValuePair<string, string>> Sections => _sections;

    // Нет файла — пустой документ.
    public static MarkdownDocument Load(string path)
        => File.Exists(path) ? Parse(File.ReadAllText(path)) : new MarkdownDocument();

    public static MarkdownDocument Parse(string text)
    {
        var document = new MarkdownDocument();
        var body = new StringBuilder();
        string? heading = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (!line.StartsWith(SectionPrefix, StringComparison.Ordinal))
            {
                _ = body.AppendLine(line);
                continue;
            }

            Flush();
            heading = line.Substring(SectionPrefix.Length).Trim();
        }

        Flush();
        return document;

        void Flush()
        {
            string content = body.ToString().Trim('\r', '\n');
            if (heading is null)
            {
                document.Preamble = content;
            }
            else
            {
                document.SetSection(heading, content);
            }

            _ = body.Clear();
        }
    }

    // Заголовок без краевых пробелов: Parse читает его так же, иначе секция задвоится.
    public void SetSection(string heading, string body)
    {
        heading = heading.Trim();
        var section = new KeyValuePair<string, string>(heading, body.Trim('\r', '\n'));
        int index = _sections.FindIndex(pair => string.Equals(pair.Key, heading, StringComparison.Ordinal));
        if (index >= 0)
        {
            _sections[index] = section;
        }
        else
        {
            _sections.Add(section);
        }
    }

    public override string ToString()
    {
        var builder = new StringBuilder();
        if (Preamble.Length > 0)
        {
            _ = builder.AppendLine(Preamble.Trim('\r', '\n')).AppendLine();
        }

        foreach (KeyValuePair<string, string> section in _sections)
        {
            _ = builder.Append(SectionPrefix).AppendLine(section.Key).AppendLine();
            if (section.Value.Length > 0)
            {
                _ = builder.AppendLine(section.Value).AppendLine();
            }
        }

        return builder.ToString();
    }

    // Через временный файл: сбой записи не портит накопленный отчёт.
    public void Save(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = DirectoryLocator.EnsureCreated(directory);
        }

        string temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
        finally
        {
            // После успешной замены временного файла уже нет.
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
