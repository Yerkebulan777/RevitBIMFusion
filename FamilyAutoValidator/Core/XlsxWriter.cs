using System.Globalization;
#if NETFRAMEWORK || WINDOWS
// WPF projects do not import System.IO implicitly.
using System.IO;
#endif
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using CommonUtils.FileSystem;

namespace FamilyAutoValidator.Core;

/// <summary>Минимальный xlsx-писатель (порт WriteXlsx/SheetXml/ColName из WebCheckerModel) на ZipArchive вместо System.IO.Packaging.</summary>
public static class XlsxWriter
{
    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string ContentTypesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string RelNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRelNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private const string StylesXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
        + "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts>"
        + "<fills count=\"5\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF215A96\"/></patternFill></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFEEC9DA\"/></patternFill></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF58F5A7\"/></patternFill></fill></fills>"
        + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
        + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
        + "<cellXfs count=\"4\">"
        + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
        + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>"
        + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"3\" borderId=\"0\" xfId=\"0\" applyFill=\"1\"/>"
        + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"4\" borderId=\"0\" xfId=\"0\" applyFill=\"1\"/>"
        + "</cellXfs></styleSheet>";

    public static void Write(string path, IReadOnlyList<XlsxSheet> sheets)
    {
        string tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (FileStream stream = new(tmpPath, FileMode.Create))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "[Content_Types].xml", BuildContentTypes(sheets));
                WriteEntry(zip, "_rels/.rels",
                    $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""{RelNamespace}""><Relationship Id=""rIdWb"" Type=""{OfficeRelNamespace}/officeDocument"" Target=""xl/workbook.xml""/></Relationships>");
                WriteEntry(zip, "xl/workbook.xml", BuildWorkbook(sheets));
                WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRels(sheets));
                WriteEntry(zip, "xl/styles.xml", StylesXml);
                for (int index = 0; index < sheets.Count; index++)
                {
                    WriteEntry(zip, $"xl/worksheets/sheet{index + 1}.xml", BuildSheet(sheets[index]));
                }
            }

            FileCleaner.MoveOver(tmpPath, path);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tmpPath);
        }
    }

    private static string BuildContentTypes(IReadOnlyList<XlsxSheet> sheets)
    {
        var overrides = new StringBuilder();
        overrides.Append($@"<Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>");
        for (int index = 0; index < sheets.Count; index++)
        {
            overrides.Append($@"<Override PartName=""/xl/worksheets/sheet{index + 1}.xml"" ContentType=""{WorksheetContentType}""/>");
        }

        overrides.Append(@"<Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>");
        return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""{ContentTypesNamespace}""><Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/><Default Extension=""xml"" ContentType=""application/xml""/>{overrides}</Types>";
    }

    private static string BuildWorkbook(IReadOnlyList<XlsxSheet> sheets)
    {
        var sheetTags = new StringBuilder();
        for (int index = 0; index < sheets.Count; index++)
        {
            string name = Escape(sheets[index].Name);
            sheetTags.Append($@"<sheet name=""{name}"" sheetId=""{index + 1}"" r:id=""rId{index + 1}""/>");
        }

        return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""{OfficeRelNamespace}""><sheets>{sheetTags}</sheets></workbook>";
    }

    private static string BuildWorkbookRels(IReadOnlyList<XlsxSheet> sheets)
    {
        var relationships = new StringBuilder();
        for (int index = 0; index < sheets.Count; index++)
        {
            relationships.Append($@"<Relationship Id=""rId{index + 1}"" Type=""{OfficeRelNamespace}/worksheet"" Target=""worksheets/sheet{index + 1}.xml""/>");
        }

        relationships.Append($@"<Relationship Id=""rIdSt"" Type=""{OfficeRelNamespace}/styles"" Target=""styles.xml""/>");
        return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""{RelNamespace}"">{relationships}</Relationships>";
    }

    private static string BuildSheet(XlsxSheet sheet)
    {
        var xml = new StringBuilder(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
        xml.Append(@"<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">");
        xml.Append(@"<sheetFormatPr defaultRowHeight=""15""/>");
        xml.Append($@"<cols><col min=""1"" max=""16384"" width=""{sheet.ColWidth}"" customWidth=""1""/></cols><sheetData>");
        for (int rowIndex = 0; rowIndex < sheet.Rows.Count; rowIndex++)
        {
            IReadOnlyList<XlsxCell> cells = sheet.Rows[rowIndex];
            if (cells.Count == 0)
            {
                continue;
            }

            xml.Append($@"<row r=""{rowIndex + 1}"">");
            for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
            {
                AppendCell(xml, cells[cellIndex], ColName(cellIndex), rowIndex + 1);
            }

            xml.Append("</row>");
        }

        xml.Append("</sheetData></worksheet>");
        return xml.ToString();
    }

    private static void AppendCell(StringBuilder xml, XlsxCell cell, string column, int row)
    {
        string reference = column + row.ToString(CultureInfo.InvariantCulture);
        string style = cell.Style != 0 ? $@" s=""{cell.Style}""" : string.Empty;
        switch (cell.Value)
        {
            case null:
                if (cell.Style != 0)
                {
                    xml.Append($@"<c r=""{reference}""{style}/>");
                }

                return;
            case int or double:
                string? number = Convert.ToString(cell.Value, CultureInfo.InvariantCulture);
                xml.Append($@"<c r=""{reference}""{style}><v>{number}</v></c>");
                return;
            default:
                xml.Append($@"<c r=""{reference}""{style} t=""inlineStr""><is><t xml:space=""preserve"">{Escape(cell.Value.ToString())}</t></is></c>");
                return;
        }
    }

    private static string ColName(int index)
    {
        string name = string.Empty;
        for (index++; index > 0; index = (index - 1) / 26)
        {
            name = (char)(65 + (index - 1) % 26) + name;
        }

        return name;
    }

    private static string Escape(string? value)
    {
        if (value is null or "")
        {
            return string.Empty;
        }

        var filtered = new StringBuilder(value.Length);
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if (XmlConvert.IsXmlChar(character))
            {
                filtered.Append(character);
            }
            else if (char.IsSurrogatePair(value, index))
            {
                filtered.Append(value, index, 2);
                index++;
            }
        }

        string? escaped = SecurityElement.Escape(filtered.ToString());
#if NETFRAMEWORK
        // .NET Framework does not annotate Escape as non-null for non-null input.
        return escaped!;
#else
        return escaped;
#endif
    }

    private static void WriteEntry(ZipArchive zip, string entryName, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
