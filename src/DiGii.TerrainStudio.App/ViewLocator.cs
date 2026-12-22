using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace DiGii.TerrainStudio.App;

/// <summary>Shows a panel's view model with its view: FooViewModel → Views.FooView.</summary>
public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? data)
    {
        if (data is null) return null;
        var name = data.GetType().FullName!.Replace(".ViewModels.", ".Views.").Replace("ViewModel", "View");
        var type = typeof(ViewLocator).Assembly.GetType(name);
        return type is not null
            ? (Control)Activator.CreateInstance(type)!
            : new TextBlock { Text = "No view for " + data.GetType().Name };
    }

    public bool Match(object? data) =>
        data is not null && data.GetType().Namespace == "DiGii.TerrainStudio.App.ViewModels" && data.GetType().Name.EndsWith("ViewModel");
}
