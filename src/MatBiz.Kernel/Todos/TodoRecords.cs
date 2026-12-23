using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Todos;

/// <summary>
/// A point of "Zu erledigen", table <c>kernel.Todo</c> (record type <c>kernel.todo</c>): reported by a module under a stable
/// <see cref="Key"/> with a text key and its values (every person reads it in their language), or written by a person with free text
/// (<see cref="Title"/>, <see cref="Note"/>; no key, no module). Who sees it: who has its <see cref="Permission"/> and may read
/// its record, the one it was given to, and for an own point the person who wrote it.
/// </summary>
internal sealed class Todo : CompanyEntity
{
    public const int KeyLength = 200;

    public const int TitleLength = 200;

    public const int NoteLength = 2000;

    public const int HrefLength = 500;

    /// <summary>The module's stable key (<c>invoicing.invoice.overdue:&lt;id&gt;</c>); null for an own point.</summary>
    public string? Key { get; set; }

    /// <summary>The module that reported it; null for an own point.</summary>
    public string? Module { get; set; }

    /// <summary>The kind (<c>invoice.overdue</c>); null for an own point.</summary>
    public string? Kind { get; set; }

    /// <summary>The text key of the title; its key with <c>.Line</c> is the second line, when the catalogue has it.</summary>
    public string? TitleKey { get; set; }

    /// <summary>The values of the placeholders of title and second line, a JSON array of texts (<c>jsonb</c>).</summary>
    public string Args { get; set; } = "[]";

    /// <summary>The title of an own point.</summary>
    public string? Title { get; set; }

    /// <summary>The note of an own point.</summary>
    public string? Note { get; set; }

    public string? RecordType { get; set; }

    public Guid? RecordId { get; set; }

    /// <summary>The text key of the button.</summary>
    public string? ActionKey { get; set; }

    /// <summary>Where the button leads: a local path.</summary>
    public string? ActionHref { get; set; }

    public string Icon { get; set; } = "list-checks";

    public TodoSeverity Severity { get; set; }

    public DateOnly? DueDate { get; set; }

    /// <summary>The right that makes a module's point visible; null for every member.</summary>
    public string? Permission { get; set; }

    public long? AssigneeAccountId { get; set; }

    public TodoState State { get; set; }

    public DateTime? ClosedAt { get; set; }

    public TodoClosedBy? ClosedBy { get; set; }
}

internal sealed class TodoConfiguration : IEntityTypeConfiguration<Todo>
{
    public void Configure(EntityTypeBuilder<Todo> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique().HasFilter("\"Key\" IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.State, x.DueDate });
        builder.HasIndex(x => new { x.CompanyId, x.Module, x.Kind });
        builder.Property(x => x.Key).HasMaxLength(Todo.KeyLength);
        builder.Property(x => x.Module).HasMaxLength(64);
        builder.Property(x => x.Kind).HasMaxLength(100);
        builder.Property(x => x.TitleKey).HasMaxLength(200);
        builder.Property(x => x.Args).HasColumnType("jsonb");
        builder.Property(x => x.Title).HasMaxLength(Todo.TitleLength);
        builder.Property(x => x.Note).HasMaxLength(Todo.NoteLength);
        builder.Property(x => x.RecordType).HasMaxLength(100);
        builder.Property(x => x.ActionKey).HasMaxLength(200);
        builder.Property(x => x.ActionHref).HasMaxLength(Todo.HrefLength);
        builder.Property(x => x.Icon).HasMaxLength(50);
        builder.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Permission).HasMaxLength(64);
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ClosedBy).HasConversion<string>().HasMaxLength(20);
    }
}
