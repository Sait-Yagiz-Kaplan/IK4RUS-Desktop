namespace IK4RUS.Desktop.Core.Modules;

/// <summary>
/// Architectural module contracts reserved for deferred Phases 2 & 3.
/// No fake controls or dummy implementations are rendered in Phase 1 UI.
/// </summary>
public interface IDeferredModule
{
    string ModuleName { get; }
    string PlannedPhase { get; }
    bool IsImplemented { get; }
}

public interface IMediaModule : IDeferredModule { }
public interface IHardwareTelemetryModule : IDeferredModule { }
public interface IWorkspacesModule : IDeferredModule { }
public interface IShelfModule : IDeferredModule { }
