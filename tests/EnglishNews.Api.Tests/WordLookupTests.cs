using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core.Parsing;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 閱讀時點重點單字、加入單字卡（#16）：管理員同步樣本課程 → 課文 API 回傳單字標示 → 成員加入單字卡。
/// 假原站讀虛構樣本 <c>tests/fixtures/source-site</c>（Easier 的 cloudberry-garden、Harder 的 clockwork-fox）。
/// </summary>
public sealed class WordLookupTests : IDisposable
{
    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private async Task<int> SyncAndFindAsync(string slug)
    {
        using var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        return (await LessonsAsync(admin)).Single(l => l.Slug == slug).Id;
    }

    private async Task<HttpClient> MemberAsync()
    {
        var client = _factory.CreateClient();
        var member = await MemberTestHost.CreateMemberAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/session", new { memberId = member!.Id, pin = "1234" }, Ct)).StatusCode);
        return client;
    }

    private static async Task<LessonLevelResponse> LevelAsync(HttpClient client, int lessonId, int level) =>
        (await client.GetFromJsonAsync<LessonLevelResponse>($"/api/lessons/{lessonId}/levels/{level}", Ct))!;

    /// <summary>某個難度標出的單字：（課文中的原文, 單字表條目）。</summary>
    private static List<(string Text, string Word)> Marked(LessonLevelResponse level) =>
        [.. level.Paragraphs.SelectMany(p => p.Sentences.Select((sentence, i) => (sentence, marks: p.Marks[i])))
            .SelectMany(x => x.marks.Select(m => (x.sentence[m.Start..m.End], m.Word)))];

    private static async Task<List<FlashcardResponse>> CardsAsync(HttpClient client, int? lessonId = null) =>
        (await client.GetFromJsonAsync<List<FlashcardResponse>>("/api/me/flashcards" + (lessonId is null ? "" : $"?lessonId={lessonId}"), Ct))!;

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int lessonId, string? word) =>
        client.PostAsJsonAsync($"/api/me/lessons/{lessonId}/flashcards", new AddFlashcardRequest(word), Ct);

    // ── 課文中的單字標示 ───────────────────────────────

    [Theory]
    [InlineData("cloudberry-garden", new[] { 0, 1, 2, 3 })]
    [InlineData("clockwork-fox", new[] { 4, 5, 6 })]
    public async Task 各難度課文都標出出現的本課單字_位置對得上課文原文(string slug, int[] levels)
    {
        var id = await SyncAndFindAsync(slug);
        using var client = await _factory.CreateMemberClientAsync();
        var vocabulary = (await client.GetFromJsonAsync<LessonVocabularyResponse>($"/api/lessons/{id}/vocabulary", Ct))!;
        Assert.Equal(14, vocabulary.Entries.Count);

        foreach (var level in levels)
        {
            var text = await LevelAsync(client, id, level);
            var marked = Marked(text);
            Assert.NotEmpty(marked);
            // 標出的字一定是單字表裡的字，且標示的文字確實是課文原文的一段
            Assert.All(marked, m => Assert.Contains(m.Word, vocabulary.Entries.Select(e => e.Word)));
            Assert.All(text.Paragraphs, p => Assert.Equal(p.Sentences.Count, p.Marks.Count));
            Assert.All(text.Paragraphs.SelectMany(p => p.Marks.Zip(p.Sentences)), pair =>
            {
                var starts = pair.First.Select(m => m.Start).ToList();
                Assert.Equal(starts.Order(), starts); // 依出現順序、不重疊
                Assert.All(pair.First.Zip(pair.First.Skip(1)), n => Assert.True(n.First.End <= n.Second.Start));
                Assert.All(pair.First, m => Assert.InRange(m.End, m.Start + 1, pair.Second.Length));
            });

            // 單字表裡的字只要原形或常見變化形出現在課文，就一定有標示：用最簡單的文字比對交叉檢查
            var plain = string.Join(' ', text.Paragraphs.SelectMany(p => p.Sentences)).ToLowerInvariant();
            foreach (var entry in vocabulary.Entries.Where(e => !e.Word.Contains(' ')))
            {
                var surface = System.Text.RegularExpressions.Regex.IsMatch(plain, $@"\b{System.Text.RegularExpressions.Regex.Escape(entry.Word.ToLowerInvariant())}\b");
                if (surface) Assert.Contains(marked, m => m.Word == entry.Word);
            }
        }
    }

    [Fact]
    public async Task 較簡單難度用原形或複數時仍標出單字表的變化形_並標出片語()
    {
        var id = await SyncAndFindAsync("cloudberry-garden");
        using var client = await _factory.CreateMemberClientAsync();

        // 單字表是 covered，Level 1 的課文用原形 top
        var level1 = Marked(await LevelAsync(client, id, 1));
        Assert.Contains(("cover", "covered"), level1);
        Assert.Contains(("keepers of seeds", "keepers of seeds"), level1);
        // Level 3 保留過去式、名詞及片語的單字標示
        var level3 = Marked(await LevelAsync(client, id, 3));
        Assert.Contains(("journal", "journal"), level3);
        Assert.Contains(("covered", "covered"), level3);
        Assert.Contains(("harvest", "harvest"), level3);
        Assert.Contains(("keepers of seeds", "keepers of seeds"), level3);

        var fox = await SyncAndFindAsync("clockwork-fox");
        // 單字表是 sorted，Level 5 的課文用 sorting；單字表是 destination，Level 6 有複數 destinations
        Assert.Contains(("sorting", "sorted"), Marked(await LevelAsync(client, fox, 5)));
        Assert.Contains(("destinations", "destination"), Marked(await LevelAsync(client, fox, 6)));
    }

    [Fact]
    public async Task 沒有單字資料的課程課文照常回傳_沒有標示()
    {
        // 單字表區段被拿掉（Missing）：課文仍可讀，Marks 是空的
        var origin = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612", "261210-cloudberry-garden.html");
        _factory.Origin.Override("2612/261210-cloudberry-garden.html", File.ReadAllText(origin).Replace("<h3>Vocabulary</h3>", "<h3>其他區段</h3>"));
        var id = await SyncAndFindAsync("cloudberry-garden");
        using var client = await _factory.CreateMemberClientAsync();
        var level = await LevelAsync(client, id, 3);
        Assert.NotEmpty(level.Paragraphs);
        Assert.All(level.Paragraphs, p => Assert.All(p.Marks, Assert.Empty));
    }

    // 比對規則的取樣：輸入單字表與句子 → 輸出標出的位置（與整合測試同一份規則，這裡列出邊界情形）
    [Theory]
    [InlineData("covered", "She will cover the wall.", "cover")]
    [InlineData("sorted", "The fox sorts ten doors and is sorting them.", "sorts|sorting")]
    [InlineData("measured", "Keepers measure each seed and will measure again.", "measure|measure")]
    [InlineData("preparing", "Young people prepare for it, prepared yesterday.", "prepare|prepared")]
    [InlineData("study", "He studies hard. They studied it, studying now.", "studies|studied|studying")]
    [InlineData("plan", "We planned it; he is planning.", "planned|planning")]
    [InlineData("decide", "She decides, decided and is deciding.", "decides|decided|deciding")]
    [InlineData("go", "He went and has gone; goes too.", "went|gone|goes")]
    [InlineData("long-term", "A long term plan, or long-term goals.", "long term|long-term")]
    [InlineData("world's", "The world's best, the worlds apart.", "world's")]
    [InlineData("news", "The new report brings the news.", "news")]
    [InlineData("a", "As a rule, a cat.", "a|a")]
    [InlineData("keepers of seeds", "The keeper of seeds met several keepers of seeds.", "keeper of seeds|keepers of seeds")]
    [InlineData("covered", "Stopped by the topic.", "")]
    public void 常見詞形變化的比對規則(string vocabulary, string sentence, string expected)
    {
        var marks = new VocabularyMatcher([vocabulary]).Find(sentence);
        var texts = marks.Select(m => sentence[m.Start..m.End]).ToArray();
        Assert.Equal(expected.Length == 0 ? [] : expected.Split('|'), texts);
        Assert.All(marks, m => Assert.Equal(vocabulary, m.Word));
    }

    [Fact]
    public void 片語與單字重疊時標較長的片語_大小寫與標點不影響()
    {
        var matcher = new VocabularyMatcher(["state", "keepers of seeds"]);
        var sentence = "Eleven KEEPERS OF SEEDS, a \"state\" visit.";
        var marks = matcher.Find(sentence);
        Assert.Equal(["KEEPERS OF SEEDS", "state"], marks.Select(m => sentence[m.Start..m.End]));
        Assert.Equal(["keepers of seeds", "state"], marks.Select(m => m.Word));
    }

    // ── 單字卡 ───────────────────────────────────────

    [Fact]
    public async Task 加入單字卡後依成員保存_內容取自課程單字表()
    {
        var id = await SyncAndFindAsync("cloudberry-garden");
        using var a = await MemberAsync();

        var response = await AddAsync(a, id, "journal");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var card = (await response.Content.ReadFromJsonAsync<FlashcardResponse>(Ct))!;
        Assert.Equal("journal", card.Word);
        Assert.Equal(id, card.LessonId);
        Assert.StartsWith("A small publication", card.Definition);
        Assert.Contains("town journal.", card.Example);

        Assert.Equal([card], await CardsAsync(a));
        Assert.Equal([card], await CardsAsync(a, id));
        Assert.Empty(await CardsAsync(a, id + 1000));
    }

    [Fact]
    public async Task 重複加入同一個字不會產生重複卡片_不分大小寫與前後空白()
    {
        var id = await SyncAndFindAsync("cloudberry-garden");
        using var a = await MemberAsync();

        var first = await AddAsync(a, id, "journal");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var original = (await first.Content.ReadFromJsonAsync<FlashcardResponse>(Ct))!;
        foreach (var again in new[] { "journal", "JOURNAL", "  Journal " })
        {
            var repeat = await AddAsync(a, id, again);
            Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
            Assert.Equal(original, await repeat.Content.ReadFromJsonAsync<FlashcardResponse>(Ct));
        }
        // 同時送出多次（例如連點、兩個裝置）也只有一張
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => AddAsync(a, id, "messenger")));
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.OK }));

        var cards = await CardsAsync(a);
        Assert.Equal(["journal", "messenger"], cards.Select(c => c.Word).Order());
    }

    [Fact]
    public async Task 單字卡以成員區分_成員_A_的卡片成員_B_看不到也不影響()
    {
        var id = await SyncAndFindAsync("cloudberry-garden");
        using var a = await MemberAsync();
        using var b = await MemberAsync();

        await AddAsync(a, id, "journal");
        Assert.Empty(await CardsAsync(b));
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(b, id, "journal")).StatusCode); // B 加入同一個字仍是新卡
        await AddAsync(b, id, "meeting");

        Assert.Equal(["journal"], (await CardsAsync(a)).Select(c => c.Word));
        Assert.Equal(["journal", "meeting"], (await CardsAsync(b)).Select(c => c.Word).Order());
    }

    [Fact]
    public async Task 同一個字在不同課各有一張卡()
    {
        var garden = await SyncAndFindAsync("cloudberry-garden");
        var fox = await SyncAndFindAsync("clockwork-fox");
        using var a = await MemberAsync();
        // journal 同時出現在 clockwork-fox 與 cloudberry-garden 的單字表，各自一張
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(a, garden, "journal")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(a, fox, "journal")).StatusCode);
        Assert.Equal(2, (await CardsAsync(a)).Count);
        Assert.Single(await CardsAsync(a, garden));
    }

    [Fact]
    public async Task 只能加入本課單字表的字_沒有登入回_401()
    {
        var id = await SyncAndFindAsync("cloudberry-garden");
        using var a = await MemberAsync();

        var outside = await AddAsync(a, id, "banana");
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Equal("word-not-in-lesson", (await outside.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(a, id, "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(a, id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AddAsync(a, 99999, "journal")).StatusCode);
        Assert.Empty(await CardsAsync(a));

        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await AddAsync(anonymous, id, "journal")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/flashcards", Ct)).StatusCode);
    }
}
