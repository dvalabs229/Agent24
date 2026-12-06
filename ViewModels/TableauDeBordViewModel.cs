using Agent24.Services;

namespace Agent24.ViewModels;

// Indisponible = wuzapi ne répond pas (ou pas à temps). NonConnecte = aucun numéro lié.
public enum EtatWhatsApp
{
    Indisponible,
    NonConnecte,
    Connecte
}

// Page d'accueil : état de l'agent, étapes de démarrage, chiffres du jour.
public class TableauDeBordViewModel
{
    public string NomCommerce { get; set; } = "";
    public EtatWhatsApp Whatsapp { get; set; } = EtatWhatsApp.Indisponible;
    public bool AgentConfigure { get; set; }
    public EtatAgent EtatAgent { get; set; } = EtatAgent.Inactif;

    public int MessagesRecusAujourdhui { get; set; }
    public int ReponsesAgentAujourdhui { get; set; }
    public int PourcentageQuota { get; set; }

    public bool WhatsappLie => Whatsapp == EtatWhatsApp.Connecte;

    // Étapes de démarrage qui restent à faire (le compte est toujours créé).
    public int EtapesRestantes => (WhatsappLie ? 0 : 1) + (AgentConfigure ? 0 : 1);
}
