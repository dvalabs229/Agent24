using System.Security.Cryptography;

namespace Agent24.Models;

public class Commerce
{
    public int Id { get; set; }
    public string Nom { get; set; } = "";

    // Texte libre : produits, tarifs, horaires, ton, consignes.
    public string FicheCommerce { get; set; } = "";

    // Utilisateur wuzapi de ce commerce (une session WhatsApp par commerce).
    // NomSessionWuzapi : nom de l'utilisateur, que wuzapi renvoie dans le champ instanceName de ses webhooks.
    // TokenWuzapi : jeton de l'utilisateur (en-tête "token" des appels wuzapi), 32 caractères hexadécimaux.
    // Nullable : un commerce créé avant l'étape 12a n'en a pas jusqu'à la reprise faite au démarrage (Program.cs).
    public string? NomSessionWuzapi { get; set; }
    public string? TokenWuzapi { get; set; }

    // true = le commerçant a mis l'agent en pause (il ne répond plus).
    public bool AgentEnPause { get; set; }

    public List<Conversation> Conversations { get; set; } = new();

    // À appeler à la création d'un commerce, une fois qu'il a son Id (donc après un premier SaveChanges),
    // puis enregistrer à nouveau.
    public void GenererSessionWuzapi()
    {
        if (Id == 0)
            throw new InvalidOperationException("Le commerce doit d'abord être enregistré pour avoir un Id.");

        NomSessionWuzapi = "commerce-" + Id;
        TokenWuzapi = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(); // 16 octets = 32 caractères
    }
}
