using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MapEditor.Core.Tips;

namespace MapEditor.App;

public partial class WhatsNewCardView : UserControl
{
    public WhatsNewCardView(WhatsNewCard card)
    {
        InitializeComponent();
        var parts = StartupTips.Parse(card.Body).ToArray();
        CardTitle.Text = card.Title;
        CardBody.Inlines.AddRange(parts.Select(DialogAppearance.TextRun).ToArray());
        AutomationProperties.SetName(CardBody, StartupTips.PlainText(parts));
        Picture.Fill = WhatsNewCardArtwork.For(card.Picture);
        if (card.Picture == WhatsNewPicture.PoiGroup) Selection.Visibility = Visibility.Visible;
        if (card.Link == WhatsNewLink.BackUpWorld) BackUpLink.Visibility = Visibility.Visible;
    }
}
