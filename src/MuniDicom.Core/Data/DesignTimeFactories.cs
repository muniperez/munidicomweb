using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MuniDicom.Core.Data;

/// <summary>Used only by <c>dotnet ef migrations</c>.</summary>
internal sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteMuniDicomDbContext>
{
    public SqliteMuniDicomDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteMuniDicomDbContext>().UseSqlite("Data Source=design.db").Options);
}

/// <summary>Used only by <c>dotnet ef migrations</c>.</summary>
internal sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<PostgresMuniDicomDbContext>
{
    public PostgresMuniDicomDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresMuniDicomDbContext>().UseNpgsql("Host=localhost;Database=munidicom").Options);
}
