using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Sends parameter resolution requests to the remote API and returns the resolved emulator parameters.
/// </summary>
public interface IParameterResolverService
{
    /// <summary>
    ///     Sends a parameter resolution request to the remote API and returns the resolved parameters.
    /// </summary>
    /// <param name="request">The request containing system name, emulator name, and ROM file information.</param>
    /// <param name="cancellationToken">A token that cancels the HTTP request.</param>
    /// <returns>The classified result carrying the resolved parameters on success.</returns>
    Task<OperationResult<ParameterResolverResult>> ResolveParametersAsync(ParameterResolverRequest request,
        CancellationToken cancellationToken = default);
}