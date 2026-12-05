namespace Agent24.ViewModels;

public class DetailConversationViewModel
{
    public int Id { get; set; }
    public string NumeroClient { get; set; } = "";
    public List<MessageConversationViewModel> Messages { get; set; } = new();
}
