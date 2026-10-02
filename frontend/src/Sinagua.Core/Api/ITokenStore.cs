namespace Sinagua.Core.Api;

/// <summary>Token de Sanctum de la sesión actual. M1 lo persistirá de forma segura.</summary>
public interface ITokenStore
{
    string? Token { get; set; }
}

public class InMemoryTokenStore : ITokenStore
{
    public string? Token { get; set; }
}
