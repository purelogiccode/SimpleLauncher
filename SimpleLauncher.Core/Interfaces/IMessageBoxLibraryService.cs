namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Compatibility marker for the legacy per-message dialog library. All workflows now use
///     <see cref="IUserDialogService" /> directly with keyed requests and feature coordinators;
///     new code should depend on <see cref="IUserDialogService" /> instead of this interface.
/// </summary>
public interface IMessageBoxLibraryService : IUserDialogService
{
}
