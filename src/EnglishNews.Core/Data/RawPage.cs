namespace EnglishNews.Core.Data;

/// <summary>保存在本機的原站原始頁面，供日後重新解析，也讓同一頁不會重抓。</summary>
public sealed class RawPage
{
    public int Id { get; set; }

    /// <summary>原站的相對路徑，例如 <c>2612/261210-cloudberry-garden.html</c>。</summary>
    public required string SourcePath { get; set; }

    /// <summary>相對於媒體資料夾的本機路徑，例如 <c>raw/2612/261210-cloudberry-garden.html</c>。</summary>
    public required string LocalPath { get; set; }

    public DateTime FetchedAt { get; set; }
}
