using Microsoft.EntityFrameworkCore;

namespace PostgresOutbox.Tests;

public class ModelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddOutbox_LeavesTableToAnotherContext_WhenExcludedFromMigrations(bool exclude)
    {
        using var context = new ModuleDbContext(exclude);

        context.Database.GenerateCreateScript()
            .Contains("CREATE TABLE app.events", StringComparison.Ordinal)
            .ShouldBe(!exclude);
    }

    private sealed class ModuleDbContext(bool exclude) : DbContext
    {
        // No connection is opened: only the script is generated.
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseNpgsql("Host=unused").EnableServiceProviderCaching(false);

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.AddOutbox("app", "events", exclude);
    }
}
