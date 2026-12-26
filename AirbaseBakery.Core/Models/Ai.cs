using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>Which AI service fills in recipes and prices. One row, or none while it isn't set up.</summary>
public class AiSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>A key of <see cref="AiProviders"/>.</summary>
    [MaxLength(20)]
    public string Provider { get; set; } = AiProviders.Claude;

    [MaxLength(100)]
    public string Model { get; set; } = string.Empty;

    /// <summary>Only for <see cref="AiProviders.Other"/>: where that service answers.</summary>
    [MaxLength(300)]
    public string? Address { get; set; }

    /// <summary>The API key, encrypted. It is never shown again, not even to the owner.</summary>
    [MaxLength(4000)]
    public string ProtectedKey { get; set; } = string.Empty;
}

/// <summary>An AI service the owner can choose. <paramref name="Model"/> is used unless they type another.</summary>
public sealed record AiProvider(string Key, string Name, string Model, string? Address, string? KeyPage);

public static class AiProviders
{
    public const string Claude = "claude";
    public const string OpenAi = "openai";
    public const string Gemini = "gemini";
    public const string Other = "other";

    /// <summary>Gemini and most others speak OpenAI's language at their own address.</summary>
    public static readonly IReadOnlyList<AiProvider> All =
    [
        new(Claude, "Claude (Anthropic)", "claude-haiku-5-5", null, "https://platform.claude.com/settings/keys"),
        new(OpenAi, "ChatGPT (OpenAI)", "gpt-6-luna", null, "https://platform.openai.com/api-keys"),
        new(Gemini, "Gemini (Google)", "gemini-helium", "https://generativelanguage.googleapis.com/v1beta/openai/", "https://aistudio.google.com/apikey"),
        new(Other, "Another one", string.Empty, null, null)
    ];

    public static AiProvider? Find(string? key) => All.FirstOrDefault(p => p.Key == key);
}
