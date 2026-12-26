using Dockhaven.Services.Ai;

namespace Dockhaven.Models;

/// <summary>
/// Settings of "Mars". A missing record, or no provider, means the feature is off. The keys are not here
/// (<see cref="AiKeyStore"/>), and a restore never takes the provider, its address or the model from a backup.
/// </summary>
public sealed record MarsSettings(string Provider = "", string Endpoint = "", string Model = "")
{
    /// <summary>
    /// Settings from a file are untrusted: put every value back into its allowed range here. An address that is not safe stays
    /// as written, so that <see cref="Mars.Address"/> refuses it; repairing it would send the text somewhere the person did not choose.
    /// </summary>
    public MarsSettings Clean()
    {
        var endpoint = Endpoint?.Trim() ?? "";
        if (!Mars.IsProvider(Provider) || endpoint.Length > 300 || endpoint.Any(char.IsControl)) return new();
        var model = Model is null || Model.Length > 100 || Model.Any(char.IsControl) ? "" : Model.Trim();
        return new(Provider, endpoint, model);
    }
}
