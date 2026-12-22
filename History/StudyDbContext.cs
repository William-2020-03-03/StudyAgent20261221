using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

internal sealed class StudyDbContext(DbContextOptions<StudyDbContext> options) : DbContext(options)
{
    public const int DefaultUserId = 1;

    public DbSet<StudyUser> Users => Set<StudyUser>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<SavedMessage> Messages => Set<SavedMessage>();
    public DbSet<MemoryJob> MemoryJobs => Set<MemoryJob>();
    public DbSet<StudyMemory> Memories => Set<StudyMemory>();
    public DbSet<KnowledgeChunk> KnowledgeChunks => Set<KnowledgeChunk>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // 3.1 先创建一个用户，用户归属由服务端指定。
        modelBuilder.Entity<StudyUser>().HasData(new StudyUser { Id = DefaultUserId });

        var conversation = modelBuilder.Entity<Conversation>();
        conversation.HasOne<StudyUser>().WithMany().HasForeignKey(c => c.UserId);
        conversation.HasIndex(c => new { c.UserId, c.UpdatedAtUtc });
        conversation.Property(c => c.Version).IsConcurrencyToken();

        var message = modelBuilder.Entity<SavedMessage>();
        message.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
        message.HasIndex(m => new { m.ConversationId, m.Position }).IsUnique();

        var job = modelBuilder.Entity<MemoryJob>();
        job.HasKey(j => j.SourceMessageId);
        job.HasOne(j => j.SourceMessage).WithOne().HasForeignKey<MemoryJob>(j => j.SourceMessageId)
            .OnDelete(DeleteBehavior.Cascade);
        job.Property(j => j.Status).HasConversion<string>();
        job.HasIndex(j => new { j.Status, j.NextAttemptUtc });

        var memory = modelBuilder.Entity<StudyMemory>();
        memory.HasOne<StudyUser>().WithMany().HasForeignKey(m => m.UserId);
        memory.HasOne<SavedMessage>().WithMany().HasForeignKey(m => m.SourceMessageId)
            .OnDelete(DeleteBehavior.Cascade);
        memory.Property(m => m.Status).HasConversion<string>();
        memory.HasIndex(m => new { m.UserId, m.Key, m.Status }).IsUnique();

        modelBuilder.Entity<KnowledgeChunk>().HasKey(c => new { c.Source, c.Position });
    }

    public static string ConnectionString(string root)
    {
        var directory = Path.Combine(root, "App_Data");
        Directory.CreateDirectory(directory);
        return new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "study.db"),
            ForeignKeys = true
        }.ToString();
    }
}

internal sealed class StudyUser
{
    public int Id { get; set; }
}

internal sealed class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int UserId { get; set; }
    public required string Title { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int Version { get; set; }
}

internal sealed class SavedMessage
{
    public long Id { get; set; }
    public Guid ConversationId { get; set; }
    public int Position { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public required string Role { get; set; }
    public required string Content { get; set; }
    public bool HadImage { get; set; }
    public bool Truncated { get; set; }
    public string? ToolRunsJson { get; set; }
}

// 生成迁移只需要模型定义，无需运行网站或访问孩子的数据库。
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<StudyDbContext>
{
    public StudyDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<StudyDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        return new StudyDbContext(options);
    }
}
