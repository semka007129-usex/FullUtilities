using System.Windows.Controls;

namespace FullUtilities.Modules.Antivirus.Pages;

/// <summary>Справочник «Информация о вирусах» (текст — в <see cref="VirusInfoContent"/>).</summary>
public partial class VirusInfoPage : UserControl
{
    public VirusInfoPage()
    {
        InitializeComponent();
        IntroText.Text = L.IsEnglish ? VirusInfoContentEn.Intro : VirusInfoContent.Intro;
        TypesList.ItemsSource = L.IsEnglish ? VirusInfoContentEn.Types : VirusInfoContent.Types;
        TipsList.ItemsSource = L.IsEnglish ? VirusInfoContentEn.Protection : VirusInfoContent.Protection;
    }
}
