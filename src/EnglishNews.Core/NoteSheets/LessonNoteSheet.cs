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
/// 課文接著手寫筆記區：課文結束後該頁還有三分之一頁以上，手寫筆記區就填滿剩餘空間；不足時移到新的一頁並占滿整頁。
/// </summary>
public static class LessonNoteSheet
{
    private const string FontFamily = "Noto Sans TC";
    private const string Ink = "#1C1C1C";
    private const string SecondaryInk = "#555555";
    private const string FooterInk = "#777777";
    private const string FieldLine = "#888888";
    private const string Rule = "#333333";
    private const string WritingLine = "#BDBDBD";

    /// <summary>手寫橫線的間距（公釐）。</summary>
    private const float WritingLineSpacing = 9;

    /// <summary>段落之間的距離（公釐），也是課文與手寫筆記區之間的距離。</summary>
    private const float ParagraphSpacing = 3;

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
                // 間距只加在同一頁的項目之間，所以移到新的一頁的手寫筆記區會從頁面最上方開始
                column.Spacing(ParagraphSpacing, Unit.Millimetre);
                column.Item().PaddingBottom(1, Unit.Millimetre).Element(c => ComposeHeading(c, content));
                foreach (var paragraph in content.Paragraphs)
                {
                    column.Item().Text(text => ComposeParagraph(text, paragraph));
                }
                // 至少要有三分之一頁高，放不下就整個移到下一頁（EnsureSpace 只在內容本身要跨頁時才換頁，這裡不適用）。
                // 排到這裡時，課文後面的段落間距已經用掉，要從門檻扣回來。
                column.Item().MinHeight(PageSizes.A4.Height / 3 - Millimetres(ParagraphSpacing))
                    .PaddingTop(2, Unit.Millimetre).Element(ComposeNotes);
            });
            page.Footer().Element(c => ComposeFooter(c, content));
        }))
        .WithMetadata(new DocumentMetadata { Title = $"{content.Title}・難度 {content.Level}", Language = "zh-Hant" })
        .GeneratePdf();

    /// <summary>第一頁上方：課文資料、手寫欄，以及課文標題（太長時折行）。</summary>
    private static void ComposeHeading(IContainer container, NoteSheetContent content) =>
        container.Column(column =>
        {
            column.Item().Element(c => ComposeInfo(c, content));
            column.Item().PaddingTop(4, Unit.Millimetre).Text(content.Title).FontSize(19).Bold().LineHeight(1.3f);
        });

    /// <summary>左側是難度、課程日期與字數，右側是「姓名」「日期」手寫欄。</summary>
    private static void ComposeInfo(IContainer container, NoteSheetContent content) =>
        container.DefaultTextStyle(style => style.FontSize(9.5f).FontColor(SecondaryInk)).Row(row =>
        {
            row.RelativeItem().Text(string.Create(CultureInfo.InvariantCulture,
                $"難度 {content.Level}・{content.Date:yyyy 年 M 月 d 日}・約 {content.WordCount} 字"));
            foreach (var label in new[] { "姓名", "日期" })
            {
                row.AutoItem().PaddingLeft(3.5f, Unit.Millimetre).Text(label);
                row.ConstantItem(28, Unit.Millimetre).PaddingLeft(1, Unit.Millimetre)
                    .BorderBottom(0.3f, Unit.Millimetre).BorderColor(FieldLine);
            }
        });

    /// <summary>每頁下方：左側是課名與難度，右側是「第幾頁 / 共幾頁」。課名太長時折行，不截斷。</summary>
    private static void ComposeFooter(IContainer container, NoteSheetContent content) =>
        container.PaddingTop(3, Unit.Millimetre).DefaultTextStyle(style => style.FontSize(8.5f).FontColor(FooterInk)).Row(row =>
        {
            row.RelativeItem().Text($"{content.Title}・難度 {content.Level}");
            row.AutoItem().PaddingLeft(5, Unit.Millimetre).Text(text =>
            {
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        });

    /// <summary>一個段落；本課單字加上點線底線，底線只畫到單字本身，不含前後的標點與空白。</summary>
    private static void ComposeParagraph(TextDescriptor text, IReadOnlyList<MarkedSentence> sentences)
    {
        text.DefaultTextStyle(style => style.FontSize(12.5f).LineHeight(1.75f));
        for (var i = 0; i < sentences.Count; i++)
        {
            if (i > 0) text.Span(" ");
            var (sentence, marks) = sentences[i];
            var position = 0;
            foreach (var mark in marks)
            {
                if (mark.Start > position) text.Span(sentence[position..mark.Start]);
                text.Span(sentence[mark.Start..mark.End]).Underline().DecorationDotted().DecorationThickness(2);
                position = mark.End;
            }
            if (position < sentence.Length) text.Span(sentence[position..]);
        }
    }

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
