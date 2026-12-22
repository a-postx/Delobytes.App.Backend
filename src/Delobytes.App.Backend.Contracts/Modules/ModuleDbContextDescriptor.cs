namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// Describes a module DbContext whose migrations the host applies on startup.
/// </summary>
/// <param name="ContextType">Concrete DbContext type.</param>
/// <param name="ModuleName">Module the context belongs to, used in migration logs.</param>
public sealed record ModuleDbContextDescriptor(Type ContextType, string ModuleName);
