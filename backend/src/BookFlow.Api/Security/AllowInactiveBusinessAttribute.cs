namespace BookFlow.Api.Security;

/// <summary>
/// Marks an action or controller as exempt from business activation enforcement.
/// Endpoints marked with this attribute can be executed even when the owner's business
/// is deactivated in SQL Server (e.g., account security and session termination per ADR-0004 §1).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AllowInactiveBusinessAttribute : Attribute
{
}

