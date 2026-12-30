namespace HrmApi.Application.Common.Interfaces
{
    /// <summary>
    /// Vẽ văn bản A4 từ chữ có đánh dấu đơn giản: "# " là tiêu đề giữa trang, "## " là đề mục,
    /// "&gt; " là dòng canh giữa, "[ký] trái | phải" là hai ô ký, còn lại là đoạn văn.
    /// </summary>
    public interface IDocumentPdfRenderer
    {
        byte[] Render(string title, string content);
    }
}
