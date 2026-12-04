namespace Agent24.Services;

/// <summary>Un message de la conversation envoyé au LLM. Role vaut "user" ou "assistant".</summary>
public record MessageLlm(string Role, string Texte);

public interface IFournisseurLlm
{
    /// <summary>
    /// Demande une réponse au LLM. Retourne toujours un texte (un message de repli poli si le modèle
    /// refuse ou répond dans le vide). Lève une exception si l'appel échoue (réseau, clé, erreur HTTP).
    /// </summary>
    Task<string> RepondreAsync(string promptSysteme, IReadOnlyList<MessageLlm> messages, CancellationToken ct = default);
}
