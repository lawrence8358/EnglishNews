using System.Globalization;
using System.Text;
using EnglishNews.Core.Parsing;
using QuestPDF;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace EnglishNews.Core.NoteSheets;

/// <summary>排一份課文筆記單需要的內容：單一課程、單一難度。</summary>
/// <param name="Paragraphs">課文段落，每段是切好的句子。</param>
public sealed record NoteSheetContent(
    string Title,
    DateOnly Date,
    int Level,
    int WordCount,
    IReadOnlyList<IReadOnlyList<MarkedSentence>> Paragraphs);

/// <summary>
/// 課文筆記單的排版（ADR-0008）：輸入課文內容，輸出 PDF 位元組；不存取資料庫，也不寫檔。
/// 目前是基本版：標題、課文、手寫筆記區。日期、字數與單字標示已在輸入中，但還沒有排進版面。
/// </summary>
public static class LessonNoteSheet
{
    private const string FontFamily = "Noto Sans TC";
    private const string Ink = "#1C1C1C";
    private const string Rule = "#333333";
    private const string WritingLine = "#BDBDBD";

    /// <summary>手寫橫線的間距（公釐）。</summary>
    private const float WritingLineSpacing = 9;

    /// <summary>課文結束後至少要剩這麼高（公釐），手寫筆記區才接在同一頁，否則移到下一頁。</summary>
    private const float MinimumNotesHeight = 45;

    static LessonNoteSheet()
    {
        // 個人使用，符合 Community 授權；改由公司或組織使用時要重新確認資格（ADR-0008）
        Settings.License = LicenseType.Community;
        // 只用隨程式附上的字型，不找系統字型，也不掃描整個程式目錄，每台主機印出來都一樣
        Settings.UseSystemFonts = false;
        Settings.FontDiscoveryPath = null;
        // 課文偶爾出現字型沒有的符號時照樣產生，不要整份失敗
        Settings.ThrowOnMissingTextGlyphs = false;
        foreach (var file in new[] { "NotoSansTC-Regular.otf", "NotoSansTC-Bold.otf" })
        {
            FontManager.RegisterFontFromFile(Path.Combine(AppContext.BaseDirectory, "fonts", file));
        }
    }

    public static byte[] Render(NoteSheetContent content) =>
        Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(17, Unit.Millimetre);
            page.MarginTop(15, Unit.Millimetre);
            page.MarginBottom(11, Unit.Millimetre);
            page.DefaultTextStyle(style => style.FontFamily(FontFamily).FontColor(Ink));
            page.Content().Column(column =>
            {
                column.Item().Text(content.Title).FontSize(19).Bold().LineHeight(1.3f);
                column.Item().PaddingTop(4, Unit.Millimetre).Element(c => ComposeText(c, content.Paragraphs));
                column.Item().EnsureSpace(Millimetres(MinimumNotesHeight)).PaddingTop(5, Unit.Millimetre).Element(ComposeNotes);
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = $"{content.Title}・難度 {content.Level}", Language = "zh-Hant" })
        .GeneratePdf();

    private static void ComposeText(IContainer container, IReadOnlyList<IReadOnlyList<MarkedSentence>> paragraphs) =>
        container.Column(column =>
        {
            column.Spacing(3, Unit.Millimetre);
            foreach (var paragraph in paragraphs)
            {
                column.Item().Text(string.Join(' ', paragraph.Select(s => s.Text))).FontSize(12.5f).LineHeight(1.75f);
            }
        });

    /// <summary>手寫筆記區：分隔線、標題，剩下的高度全部畫上橫線。</summary>
    private static void ComposeNotes(IContainer container) =>
        container.Decoration(area =>
        {
            area.Before().BorderTop(0.4f, Unit.Millimetre).BorderColor(Rule).PaddingTop(2.5f, Unit.Millimetre)
                .Text("手寫筆記").FontSize(11).Bold();
            area.Content().Extend().Svg(WritingLines);
        });

    private static string WritingLines(Size size)
    {
        var spacing = Millimetres(WritingLineSpacing);
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size.Width} {size.Height}\">");
        for (var y = spacing; y < size.Height; y += spacing)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<line x1=\"0\" y1=\"{y}\" x2=\"{size.Width}\" y2=\"{y}\" stroke=\"{WritingLine}\" stroke-width=\"0.7\"/>");
        }
        return svg.Append("</svg>").ToString();
    }

    private static float Millimetres(float value) => value * 72 / 25.4f;
}
