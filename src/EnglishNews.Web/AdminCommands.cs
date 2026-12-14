using EnglishNews.Core.Admins;
using EnglishNews.Core.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web;

/// <summary>
/// 站台以命令列參數啟動時的維護指令（在主機上執行、直接改資料庫，不經過網站）。
/// 目前只有 <c>reset-admin-password</c>：忘記管理員密碼時用。
/// </summary>
public static class AdminCommands
{
    public const string ResetPassword = "reset-admin-password";

    /// <summary>
    /// 重設管理員密碼：新密碼取自第一個參數；沒有給參數時從標準輸入讀一行。
    /// 成功時其他裝置上的管理員登入一併失效。回傳程序結束代碼（0 成功）。
    /// </summary>
    public static async Task<int> ResetAdminPasswordAsync(IServiceProvider services, string[] args, TextReader input, TextWriter output, TextWriter error)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Admin>>();

        var account = await db.Admins.OrderBy(a => a.Id).FirstOrDefaultAsync();
        if (account is null)
        {
            await error.WriteLineAsync("還沒有設定管理員：直接開啟網站，依畫面完成首次設定即可。");
            return 1;
        }

        string? password = args.Length > 0 ? args[0] : null;
        if (password is null)
        {
            await output.WriteAsync("請輸入新的管理員密碼：");
            password = await input.ReadLineAsync();
        }
        if (!AdminRules.IsValidPassword(password))
        {
            await error.WriteLineAsync($"密碼至少要 {AdminRules.PasswordMinLength} 個字元（最多 {AdminRules.PasswordMaxLength}），沒有修改。");
            return 2;
        }

        account.PasswordHash = hasher.HashPassword(account, password!);
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await output.WriteLineAsync($"已重設管理員「{account.Username}」的密碼，其他裝置上的管理員登入已失效。");
        return 0;
    }
}
