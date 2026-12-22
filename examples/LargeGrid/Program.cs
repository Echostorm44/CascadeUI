using Cascade.UI;
using Cascade.UI.Backend.Etch;
using LargeGrid;

App.Run<LibraryView>(config =>
{
    config.UseEtch();
    config.Theme = new AppleTheme(args.Contains("--dark") ? ThemeMode.Dark : ThemeMode.Light);
});
