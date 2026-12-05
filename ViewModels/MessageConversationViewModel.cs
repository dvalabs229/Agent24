namespace Agent24.ViewModels;

// Une bulle de la page de détail.
public class MessageConversationViewModel
{
    public string Texte { get; set; } = "";
    public DateTime DateMessage { get; set; }

    // true = envoyé par l'agent (bulle à droite), false = envoyé par le client (bulle à gauche).
    public bool Sortant { get; set; }
}
