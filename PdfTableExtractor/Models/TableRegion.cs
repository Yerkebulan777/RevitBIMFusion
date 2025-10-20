namespace PdfTableExtractor.Models
{
    public record TableRegion(int PageNumber, List<TableRow> Rows)
    {
        public int PageEndNumber { get; set; } = PageNumber;
        public string Title { get; set; } = string.Empty;
    }
}