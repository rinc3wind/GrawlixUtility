using System.Windows;

namespace GrawlixUtility;

public partial class DeleteProfileDialog : Window
{
    public DeleteProfileDialog(string profileName)
    {
        InitializeComponent();
        PromptText.Text = (Ui.Slovak ? $"Odstrániť profil „{profileName}“ aj s uloženým rozložením? Túto akciu nemožno vrátiť späť." : $"Delete “{profileName}” and its saved layout? This cannot be undone.");
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
