using Natu.Presence.Integrations;
using Natu.Presence.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    internal sealed class AboutPage : PresencePage
    {
        public AboutPage(PresenceRuntime runtime, Localizer text) : base(runtime, text)
        {
            var about = Ui.Section(contentContainer, Product.Name);
            Ui.Field(L.Get("about.version"), Ui.Text(Product.Version)).AddTo(about);
            Ui.Field(L.Get("about.developer"), Ui.Text("natuki53")).AddTo(about);
            Ui.Field(L.Get("about.license"), Ui.Button("MIT License", () => DocumentWindow.Open("LICENSE.md"))).AddTo(about);
            Ui.Field("", Ui.Button(L.Get("about.notices"), () => DocumentWindow.Open("THIRD_PARTY_NOTICES.md"))).AddTo(about);
            Ui.Field(L.Get("about.documents"),
                Ui.Button(L.Get("about.guide"), () => DocumentWindow.Open(Product.GuidePath)),
                Ui.Button(L.Get("about.repository"), () => Application.OpenURL(Product.RepositoryUrl)),
                Ui.Button(L.Get("about.privacy"), () => DocumentWindow.Open("PRIVACY.md"))).AddTo(about);

            var tools = Ui.Section(contentContainer, L.Get("about.tools"));
            foreach (var tool in ExternalToolIntegration.Tools)
            {
                Ui.Field(tool.Name, Ui.Text(tool.InstalledVersion ?? L.Get("about.notInstalled")), Ui.Text(L.Get("tool." + tool.Support))).AddTo(tools);
            }

            var notice = Ui.Section(contentContainer, L.Get("about.trademarks"));
            Ui.Text(L.Get("about.trademarks.text"), "np-paragraph", "np-dim").AddTo(notice);
        }
    }
}
