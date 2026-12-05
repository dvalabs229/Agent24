namespace Agent24.Services;

/// <summary>
/// Commerce de l'utilisateur connecté. À utiliser uniquement dans les requêtes web (contrôleurs) :
/// jamais dans TraitementMessagesService ni ServiceMessages, qui tournent sans utilisateur connecté.
/// </summary>
public interface ICommerceCourant
{
    /// <summary>Identifiant du commerce de l'utilisateur connecté. Lève une exception si aucun utilisateur
    /// n'est connecté ou si son compte n'a pas de commerce.</summary>
    Task<int> ObtenirCommerceIdAsync(CancellationToken ct = default);
}
