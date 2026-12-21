namespace GeminiCodingAgent.Domain.Common;

/// <summary>Base type for all entities. IDs are UUID v7 so they sort by creation time.</summary>
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
}
