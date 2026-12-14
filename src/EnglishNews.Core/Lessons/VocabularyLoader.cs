using EnglishNews.Core.Data;
using EnglishNews.Core.Parsing;
using EnglishNews.Core.Source;

namespace EnglishNews.Core.Lessons;

/// <summary>單字獨立於各 Level 課文；同步與重新解析共用，後者只讀本機保存檔。</summary>
public sealed class VocabularyLoader(SourceFetcher fetcher)
{
    public async Task<string?> LoadAsync(Lesson lesson, bool savedOnly, CancellationToken ct)
    {
        lesson.Vocabulary.Clear();
        lesson.VocabularyError = null;
        try
        {
            var html = savedOnly
                ? await fetcher.GetSavedPageAsync(lesson.SourcePath, ct) ?? throw new SourceFetchException(lesson.SourcePath, "沒有保存的原始 HTML")
                : await fetcher.GetPageAsync(lesson.SourcePath, ct);
            var words = VocabularyParser.Parse(html);
            if (words.Count == 0)
            {
                lesson.VocabularyStatus = VocabularyStatus.Missing;
                return null;
            }

            string? problem = null;
            try
            {
                var path = Path.ChangeExtension(lesson.SourcePath, ".pdf").Replace('\\', '/');
                var bytes = await fetcher.GetFileAsync(path, savedOnly, ct);
                var answers = VocabularyParser.ReadPdfAnswers(bytes);
                words = VocabularyParser.Parse(html, answers);
                if (words.Any(w => string.IsNullOrWhiteSpace(w.Definition))) problem = "PDF 中找不到完整的單字配對答案，缺少的解釋暫不顯示。";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                problem = $"單字解釋暫時無法取得：{ex.Message}";
            }

            lesson.Vocabulary.AddRange(words.Select(w => new LessonVocabulary
            {
                Position = w.Position, Word = w.Word, Definition = w.Definition, Example = w.Example,
            }));
            lesson.VocabularyStatus = problem is null ? VocabularyStatus.Ready : VocabularyStatus.Failed;
            lesson.VocabularyError = problem is null ? null : problem[..Math.Min(problem.Length, 1000)];
        }
        catch (SourceFetchException ex)
        {
            lesson.VocabularyStatus = VocabularyStatus.Failed;
            lesson.VocabularyError = $"單字解析失敗：{ex.Reason}";
        }
        return lesson.VocabularyError;
    }
}
