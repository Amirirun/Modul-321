using Microsoft.EntityFrameworkCore;

namespace OrderService.Persistence;

public sealed class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Order>(entity =>
        {
            entity.HasKey(order => order.Id);
            entity.HasIndex(order => order.UserId);
            entity.Property(order => order.MenuName).HasMaxLength(100).IsRequired();
            entity.Property(order => order.Status).HasConversion<string>();
        });
        model.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(message => message.EventId);
            entity.HasIndex(message => new { message.OrderId, message.Sequence }).IsUnique();
            entity.HasIndex(message => new { message.PublishedAt, message.NextAttemptAt });
            entity.Property(message => message.PayloadJson).IsRequired();
            entity.HasOne<Order>().WithMany().HasForeignKey(message => message.OrderId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public enum OrderStatus { Created, Ready }

public sealed class Order
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid MenuId { get; set; }
    public string MenuName { get; set; } = string.Empty;
    public int PriceCents { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Created;
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadyAt { get; set; }
}

public sealed class OutboxMessage
{
    public Guid EventId { get; set; }
    public Guid OrderId { get; set; }
    public int Sequence { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public int AttemptCount { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public string? LastError { get; set; }
}
