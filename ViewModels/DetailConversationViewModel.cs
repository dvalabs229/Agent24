using Agent24.Models;

namespace Agent24.ViewModels;

public class DetailConversationViewModel
{
    public int Id { get; set; }
    public string NumeroClient { get; set; } = "";
    public ModeConversation Mode { get; set; }
    public List<MessageConversationViewModel> Messages { get; set; } = new();

    // Formulaire d'envoi manuel (rempli à nouveau si l'envoi échoue).
    public EnvoiManuelViewModel Envoi { get; set; } = new();
}
