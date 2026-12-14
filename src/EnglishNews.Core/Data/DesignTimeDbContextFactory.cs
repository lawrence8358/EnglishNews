using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace EnglishNews.Core.Data;

/// <summary>僅供 <c>dotnet ef migrations add</c> 使用，不影響執行期的資料庫路徑設定。</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<EnglishNewsDbContext>
{
    public EnglishNewsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<EnglishNewsDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options;
        return new EnglishNewsDbContext(options);
    }
}
