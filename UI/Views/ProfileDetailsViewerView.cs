using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Microsoft.Xna.Framework;
using rp.spark.Models;
using rp.spark.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace rp.spark.UI.Views
{
    // Facts from the player
    public class ProfileDetailsViewerView : View
    {
        private CharacterProfile _profile;
        private Container _buildPanel;

        public ProfileDetailsViewerView(CharacterProfile profile)
        {
            _profile = profile ?? new CharacterProfile();
        }

        protected override void Build(Container buildPanel)
        {
            _buildPanel = buildPanel;
            RefreshProfile();
        }

        public void SetProfile(CharacterProfile profile)
        {
            _profile = profile ?? new CharacterProfile();
            if (_buildPanel != null)
                RefreshProfile();
        }

        private void RefreshProfile()
        {
            foreach (var child in _buildPanel.Children.ToArray())
                child.Dispose();

            var size = _buildPanel.ContentRegion.Size;
            var width = Math.Max(260, size.X - 24);
            var viewport = SparkFormLayout.AddVerticalStack(_buildPanel, 0, 0, size.X, size.Y, 0, true);
            var content = SparkFormLayout.AddAutoStack(viewport, width, 12);
            var details = _profile.Details ?? new ProfileDetails();

            var left = new[]
            {
                new KeyValuePair<string, string>("Age", details.Age),
                new KeyValuePair<string, string>("Birthday", details.Birthday),
                new KeyValuePair<string, string>("Height", details.Height),
                new KeyValuePair<string, string>("Build", details.Build)
            }.Where(field => !string.IsNullOrWhiteSpace(field.Value)).ToList();
            var right = new[]
            {
                new KeyValuePair<string, string>("Aliases", details.Aliases),
                new KeyValuePair<string, string>("Home", details.Home),
                new KeyValuePair<string, string>("Birthplace", details.Birthplace),
                new KeyValuePair<string, string>("Languages", details.Languages)
            }.Where(field => !string.IsNullOrWhiteSpace(field.Value)).ToList();

            var hasContent = BuildHeader(content, details, width, left, right);

            var custom = (details.CustomFields ?? new List<ProfileCustomField>())
                .Where(field => field != null && !string.IsNullOrWhiteSpace(field.Name) && !string.IsNullOrWhiteSpace(field.Value))
                .Take(ProfileLimits.MaxCustomFields).ToList();
            if (custom.Count > 0)
            {
                hasContent = true;
                ProfileDetailsUI.AddHeading(content, "Additional Details", width);
                var customRows = SparkFormLayout.AddAutoStack(content, width, 0);
                for (var index = 0; index < custom.Count; index += 2)
                {
                    var first = new KeyValuePair<string, string>(custom[index].Name, custom[index].Value);
                    var second = new KeyValuePair<string, string>();
                    if (index + 1 < custom.Count)
                        second = new KeyValuePair<string, string>(custom[index + 1].Name, custom[index + 1].Value);

                    AddPair(customRows, first, second, width);
                }
            }

            var player = details.PlayerInformation ?? new ProfilePlayerInformation();
            if (!string.IsNullOrWhiteSpace(player.TimeZone) || !string.IsNullOrWhiteSpace(player.Availability)
                || !string.IsNullOrWhiteSpace(player.Languages) || !string.IsNullOrWhiteSpace(player.Website))
            {
                hasContent = true;
                ProfileDetailsUI.AddHeading(content, "Player Information", width);
                var playerRows = SparkFormLayout.AddAutoStack(content, width, 0);

                if (!string.IsNullOrWhiteSpace(player.Languages) || !string.IsNullOrWhiteSpace(player.TimeZone))
                    AddPair(playerRows, new KeyValuePair<string, string>("Languages", player.Languages), new KeyValuePair<string, string>("Time Zone", player.TimeZone), width);

                AddPlayerFact(playerRows, "Availability", player.Availability, width);
                AddWebsite(playerRows, player.Website, width);
            }

            if (!hasContent)
            {
                var empty = new Panel { Width = width, Parent = content };
                empty.Height = ProfileDetailsUI.AddText(empty, "No additional details have been shared.", 0, 0, width, GameService.Content.DefaultFont16, SparkViewUI.SecondaryTextColor);
            }
        }

        private bool BuildHeader(FlowPanel content, ProfileDetails details, int width, List<KeyValuePair<string, string>> left, List<KeyValuePair<string, string>> right)
        {
            var header = new Panel { Width = width, Parent = content };
            var hasPersonality = ProfileDetailsUI.AddPersonality(header, details.PersonalityType, width - 115);
            var factsWidth = width;
            if (hasPersonality)
                factsWidth -= 140;

            var height = ProfileDetailsUI.AddText(header, ProfileText.DisplayName(_profile), 0, 0, factsWidth, GameService.Content.DefaultFont32, Color.White, 40);
            var y = height + 8;
            if (left.Count > 0 || right.Count > 0)
            {
                SparkViewUI.AddLabel(header, "Character Details", 0, height + 4, factsWidth, 28, GameService.Content.DefaultFont18, ProfileDetailsUI.HeadingColor, true);
                y = height + 40;
                for (var index = 0; index < Math.Max(left.Count, right.Count); index++)
                {
                    var first = new KeyValuePair<string, string>();
                    var second = new KeyValuePair<string, string>();
                    if (index < left.Count)
                        first = left[index];
                    if (index < right.Count)
                        second = right[index];

                    var rightInset = 0;
                    if (hasPersonality && y < 90)
                        rightInset = 140;

                    y += AddPair(header, first, second, width, y, rightInset);
                }
            }

            header.Height = y;
            if (hasPersonality)
                header.Height = Math.Max(header.Height, 90);

            return hasPersonality || left.Count > 0 || right.Count > 0;
        }

        private static int AddPair(Container content, KeyValuePair<string, string> first, KeyValuePair<string, string> second, int width, int y = 0, int rightInset = 0)
        {
            const int gap = 30;
            var columnWidth = (width - gap) / 2;
            var row = new Panel { Location = new Point(0, y), Width = width, Parent = content };
            var leftHeight = ProfileDetailsUI.AddFact(row, first.Key, first.Value, 0, 0, columnWidth);
            var rightHeight = ProfileDetailsUI.AddFact(row, second.Key, second.Value, columnWidth + gap, 0, columnWidth - rightInset);
            row.Height = Math.Max(leftHeight, rightHeight);
            return row.Height;
        }

        private static void AddPlayerFact(FlowPanel content, string title, string value, int width)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            var row = new Panel { Width = width, Parent = content };
            row.Height = ProfileDetailsUI.AddFact(row, title, value, 0, 0, width);
        }

        private static void AddWebsite(FlowPanel content, string value, int width)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            var address = ProfileValidator.GetWebsiteAddress(value);
            var row = new Panel { Width = width, Parent = content };
            ProfileDetailsUI.AddText(row, "Website", 0, 0, width, GameService.Content.DefaultFont14, ProfileDetailsUI.HeadingColor, 22);
            var button = SparkViewUI.AddButton(row, "Open website", 0, 26, 150, 32);
            button.BasicTooltipText = address;
            button.Click += (s, e) => OpenWebsite(address);
            var addressHeight = ProfileDetailsUI.AddText(row, address, 164, 30, width - 164, GameService.Content.DefaultFont16, SparkViewUI.SecondaryTextColor);
            row.Height = Math.Max(62, 30 + addressHeight);
        }

        private static void OpenWebsite(string value)
        {
            var address = ProfileValidator.GetWebsiteAddress(value);
            if (address.Length == 0)
                return;

            try
            {
                Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            }
            catch
            {
                ScreenNotification.ShowNotification("Couldn't open the website.", ScreenNotification.NotificationType.Error);
            }
        }

        protected override void Unload()
        {
            _buildPanel = null;
        }
    }
}
