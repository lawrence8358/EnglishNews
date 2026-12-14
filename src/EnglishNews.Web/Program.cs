using EnglishNews.Core;
using EnglishNews.Web;
using EnglishNews.Web.Api;
using EnglishNews.Worker;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEnglishNewsCore(builder.Configuration);
builder.Services.AddMemberAuth();
builder.Services.AddAdminAuth();
builder.Services.AddAuthentication().AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, AlignerAuth>(AlignerAuth.SchemeName, _ => { });
builder.Services.AddAuthorization(options => options.AddPolicy(AlignerAuth.Policy, policy => policy.AddAuthenticationSchemes(AlignerAuth.SchemeName).RequireAuthenticatedUser()));
builder.Services.AddScoped<AlignmentCatalog>();
builder.Services.AddAccessPolicies();
builder.Services.AddPublicHosting();
builder.Services.AddEnglishNewsWorker();

var app = builder.Build();

// 啟動時自動套用 migration；資料庫與媒體資料夾路徑由 EnglishNews 設定區段指定
await app.Services.InitializeEnglishNewsAsync();

// 維護指令（例如忘記管理員密碼）：在主機上以命令列參數執行，做完就結束，不啟動網站
if (args is [AdminCommands.ResetPassword, .. var commandArgs])
{
    return await AdminCommands.ResetAdminPasswordAsync(app.Services, commandArgs, Console.In, Console.Out, Console.Error);
}

// 反向代理（X-Forwarded-*）與 noindex 要在所有其他中介軟體之前
app.UsePublicHosting();

// 同一個站台、同一個 origin：靜態檔（Vue 建置產物）＋ /api，不需要 CORS
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        // Vite 輸出的 /assets 檔名帶雜湊，可長期快取；其餘（index.html 等）每次都重新驗證
        ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets")
            ? "public,max-age=31536000,immutable"
            : "no-cache";
    }
});

// 靜態檔之後才做速率限制與身分驗證，載入前端頁面不必查資料庫
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapRobots();

// /api 預設要求成員或管理員身分；要匿名的端點（登入、首次設定、成員選擇、健康檢查）各自明確標 AllowAnonymous
var api = app.MapGroup("/api").RequireContentAccess();
api.MapHealth();
api.MapAdmin();
api.MapMembers();
api.MapMe().MapPersonalLessons().MapPersonalFlashcards().MapPersonalExercises().MapLearningStats().MapPersonalWriting();
api.MapLessons();
api.MapExercises();
api.MapLessonMedia();
api.MapSync();
app.MapAligner();
// 不存在的 /api 路徑要回 404，不能落到下面的 SPA fallback
api.MapFallback(() => Results.NotFound()).AllowAnonymous();

// SPA fallback：/lessons 這類前端路由直接開啟或重新整理時回傳 index.html（帶副檔名的缺檔仍是 404）
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();
return 0;

/// <summary>讓整合測試專案的 WebApplicationFactory 能找到入口。</summary>
public partial class Program;
