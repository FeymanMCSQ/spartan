using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Spartan;

internal sealed class LocalPane : WebView2
{
    public async Task LoadPage(bool board,string root,bool focus=false) {
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"Local"));
        await EnsureCoreWebView2Async(env);
        var web=CoreWebView2;
        web.SetVirtualHostNameToFolderMapping("spartan.test",Path.Combine(AppContext.BaseDirectory,"web"),
            CoreWebView2HostResourceAccessKind.Deny);
        web.Settings.AreDevToolsEnabled=false;
        web.Settings.AreDefaultContextMenusEnabled=false;
        web.Settings.AreBrowserAcceleratorKeysEnabled=false;
        web.Settings.AreHostObjectsAllowed=false;
        web.Settings.IsWebMessageEnabled=false;
        web.Settings.IsStatusBarEnabled=false;
        web.Settings.IsZoomControlEnabled=false;
        web.Settings.IsPinchZoomEnabled=false;
        AllowExternalDrop=false;
        var url="https://spartan.test/index.html"+(board?"#whiteboard":focus?"#study":"");
        web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=url;
        web.NewWindowRequested+=(_,e)=>e.Handled=true;
        web.DownloadStarting+=(_,e)=>e.Cancel=true;
        web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        web.Navigate(url);
    }
}
