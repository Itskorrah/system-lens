using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace SystemLens.App.Views;

/// <summary>A header that opens to show more, with a few words beside it. Based on Expander, so assistive technology knows its state.</summary>
public sealed class Disclosure : Expander
{
    public static readonly DependencyProperty SummaryProperty = DependencyProperty.Register(nameof(Summary), typeof(string), typeof(Disclosure), new PropertyMetadata(""));

    private const string Markup = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Expander">
          <StackPanel>
            <ToggleButton IsChecked="{Binding IsExpanded, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}" Content="{TemplateBinding Header}" Tag="{Binding Summary, RelativeSource={RelativeSource TemplatedParent}}" AutomationProperties.HelpText="{Binding Summary, RelativeSource={RelativeSource TemplatedParent}}" FocusVisualStyle="{DynamicResource FocusRing}" HorizontalAlignment="Left">
              <ToggleButton.Template>
                <ControlTemplate TargetType="ToggleButton">
                  <DockPanel Background="Transparent">
                    <TextBlock x:Name="Arrow" Text="&#xE76C;" FontFamily="{DynamicResource IconFont}" FontSize="10" Foreground="{DynamicResource InkMuted}" VerticalAlignment="Center" Width="16" />
                    <TextBlock Text="{TemplateBinding Content}" FontWeight="SemiBold" Foreground="{DynamicResource Ink}" VerticalAlignment="Top" />
                    <TextBlock Text="{TemplateBinding Tag}" Foreground="{DynamicResource InkMuted}" TextWrapping="Wrap" Margin="10,0,0,0" />
                  </DockPanel>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsChecked" Value="True"><Setter TargetName="Arrow" Property="Text" Value="&#xE70D;" /></Trigger>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Arrow" Property="Foreground" Value="{DynamicResource Ink}" /></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter x:Name="Body" Margin="16,2,0,0" Visibility="Collapsed" />
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property="IsExpanded" Value="True"><Setter TargetName="Body" Property="Visibility" Value="Visible" /></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    public string Summary { get => (string)GetValue(SummaryProperty); set => SetValue(SummaryProperty, value); }

    public Disclosure()
    {
        Template = (ControlTemplate)XamlReader.Parse(Markup);
        Focusable = false;
        SetResourceReference(ForegroundProperty, "Ink");
    }
}
