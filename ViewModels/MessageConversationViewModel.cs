namespace Agent24.ViewModels;

public enum AuteurMessage
{
    Client,
    Agent,
    Commercant
}

// Une bulle du fil de discussion.
public class MessageConversationViewModel
{
    public string Texte { get; set; } = "";
    public DateTime DateMessage { get; set; }

    // true = envoyé par l'agent ou le commerçant (bulle à droite), false = envoyé par le client (bulle à gauche).
    public bool Sortant { get; set; }

    // Client, Agent (réponse automatique, message d'attente compris) ou Commercant (envoi manuel).
    public AuteurMessage Auteur { get; set; }

    // Jour affiché dans le séparateur, en heure locale : « Aujourd’hui », « Hier » ou « jeudi 3 décembre ».
    public string Jour { get; set; } = "";
}
