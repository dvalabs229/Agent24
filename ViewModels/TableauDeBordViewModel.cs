namespace Agent24.ViewModels;

// Indisponible = wuzapi ne répond pas (ou pas à temps). NonConnecte = aucun numéro lié.
public enum EtatWhatsApp
{
    Indisponible,
    NonConnecte,
    Connecte
}

// Les trois cartes de la page d'accueil.
public class TableauDeBordViewModel
{
    public EtatWhatsApp Whatsapp { get; set; } = EtatWhatsApp.Indisponible;
    public int NombreConversations { get; set; }
    public int MessagesRecusAujourdhui { get; set; }
}
