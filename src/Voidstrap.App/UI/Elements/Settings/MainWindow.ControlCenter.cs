using Voidstrap.UI.Elements.Settings.Pages;

namespace Voidstrap.UI.Elements.Settings;

public partial class MainWindow
{
    internal bool OpenControlTool(Type pageType)
    {
        if (pageType == typeof(ModPacksPage))
        {
            OpenModPacksPage();
            return true;
        }

        if (AppPages.Find(pageType) is { } page)
            return OpenPage(page);

        return Navigate(pageType);
    }
}
