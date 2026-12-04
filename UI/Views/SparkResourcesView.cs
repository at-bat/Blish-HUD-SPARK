using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;
using System.Diagnostics;

namespace rp.spark.UI.Views
{
    internal class SparkResourcesView : View
    {
        private const int ContentPadding = 12;

        protected override void Build(Container buildPanel)
        {
            var contentStack = new FlowPanel
            {
                Parent = buildPanel,
                Size = buildPanel.ContentRegion.Size,
                CanScroll = true,
                FlowDirection = ControlFlowDirection.SingleTopToBottom,
                ControlPadding = new Vector2(0, 12),
                OuterControlPadding = new Vector2(ContentPadding, ContentPadding)
            };

            AddText(contentStack, "RP Resources & Projects", GameService.Content.DefaultFont18);
            AddText(contentStack, "Explore community resources and projects focused on roleplay in Guild Wars 2.");

            AddResource(contentStack,
                "Roleplaying  Guild  Directory",
                "A directory of currently active guilds recruiting new members for roleplay.",
                "Maintained by Kvalthime.",
                "https://gw2rpdirectory.carrd.co/");

            AddResource(contentStack,
                "Roleplaying  Forums",
                "Official Guild Wars 2 forums for finding RPers or discussing roleplay.",
                "Run officially by ArenaNet.",
                "https://en-forum.guildwars2.com/forum/66-roleplaying/");
        }

        private static void AddResource(FlowPanel parent, string name, string description, string credit, string url)
        {
            var resource = SparkFormLayout.AddAutoStack(parent, parent.ContentRegion.Width - ContentPadding * 2, 8);
            resource.ShowBorder = true;
            resource.OuterControlPadding = new Vector2(ContentPadding, ContentPadding);
            resource.AutoSizePadding = new Point(0, ContentPadding);

            var title = AddText(resource, name, GameService.Content.DefaultFont18);
            title.TextColor = new Color(255, 233, 180);
            title.StrokeText = true;
            AddText(resource, description);
            AddText(resource, credit);

            var actions = SparkFormLayout.AddRow(resource, resource.ContentRegion.Width - ContentPadding * 2, 30, 12);
            var websiteButton = SparkFormLayout.AddButton(actions, "Visit Website", 130, 30);
            websiteButton.Click += (s, e) => OpenWebsite(url);
            SparkFormLayout.AddLabel(actions, url, actions.Width - websiteButton.Width - 12, 30, GameService.Content.DefaultFont14, SparkViewUI.SecondaryTextColor);
        }

        private static Label AddText(FlowPanel parent, string text, BitmapFont font = null)
        {
            return new Label
            {
                Parent = parent,
                Text = text,
                Width = parent.ContentRegion.Width - ContentPadding * 2,
                Font = font ?? GameService.Content.DefaultFont14,
                TextColor = SparkViewUI.SecondaryTextColor,
                WrapText = true,
                AutoSizeHeight = true
            };
        }

        private static void OpenWebsite(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                ScreenNotification.ShowNotification("Couldn't open the resource website.", ScreenNotification.NotificationType.Error);
            }
        }
    }
}
