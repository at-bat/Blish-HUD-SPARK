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
            var hasContent = BuildHeader(content, details, width);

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

            if (left.Count > 0 || right.Count > 0)
            {
                hasContent = true;
                ProfileDetailsUI.AddHeading(content, "Character Details", width);
                for (var index = 0; index < Math.Max(left.Count, right.Count); index++)
                {
                    var first = new KeyValuePair<string, string>();
                    var second = new KeyValuePair<string, string>();
                    if (index < left.Count)
                        first = left[index];
                    if (index < right.Count)
                        second = right[index];

                    AddPair(content, first, second, width);
                }
            }

            var custom = (details.CustomFields ?? new List<ProfileCustomField>())
                .Where(field => field != null && !string.IsNullOrWhiteSpace(field.Name) && !string.IsNullOrWhiteSpace(field.Value))
                .Take(ProfileLimits.MaxCustomFields).ToList();
            if (custom.Count > 0)
            {
                hasContent = true;
                ProfileDetailsUI.AddHeading(content, "Additional Details", width);
                for (var index = 0; index < custom.Count; index += 2)
                {
                    var first = new KeyValuePair<string, string>(custom[index].Name, custom[index].Value);
                    var second = new KeyValuePair<string, string>();
                    if (index + 1 < custom.Count)
                        second = new KeyValuePair<string, string>(custom[index + 1].Name, custom[index + 1].Value);

                    AddPair(content, first, second, width);
                }
            }

            var player = details.PlayerInformation ?? new ProfilePlayerInformation();
            if (!string.IsNullOrWhiteSpace(player.TimeZone) || !string.IsNullOrWhiteSpace(player.Availability)
                || !string.IsNullOrWhiteSpace(player.Languages) || !string.IsNullOrWhiteSpace(player.Website))
            {
                hasContent = true;
                ProfileDetailsUI.AddHeading(content, "Player Information", width);
                if (!string.IsNullOrWhiteSpace(player.Languages) || !string.IsNullOrWhiteSpace(player.TimeZone))
                    AddPair(content, new KeyValuePair<string, string>("Languages", player.Languages), new KeyValuePair<string, string>("Time Zone", player.TimeZone), width);

                AddPlayerFact(content, "Availability", player.Availability, width);
                AddWebsite(content, player.Website, width);
            }

            if (!hasContent)
            {
                var empty = new Panel { Width = width, Parent = content };
                empty.Height = ProfileDetailsUI.AddText(empty, "No additional details have been shared.", 0, 0, width, GameService.Content.DefaultFont16, SparkViewUI.SecondaryTextColor);
            }
        }

        private bool BuildHeader(FlowPanel content, ProfileDetails details, int width)
        {
            var header = new Panel { Width = width, Parent = content };
            var hasPersonality = ProfileDetailsUI.AddPersonality(header, details.PersonalityType, width - 115);
            var nameWidth = width;
            if (hasPersonality)
                nameWidth -= 140;

            var height = ProfileDetailsUI.AddText(header, ProfileText.DisplayName(_profile), 0, 0, nameWidth, GameService.Content.DefaultFont32, Color.White, 40);
            if (hasPersonality)
                height = Math.Max(100, height);

            header.Height = height + 8;
            return hasPersonality;
        }

        private static void AddPair(FlowPanel content, KeyValuePair<string, string> first, KeyValuePair<string, string> second, int width)
        {
            const int gap = 30;
            var columnWidth = (width - gap) / 2;
            var row = new Panel { Width = width, Parent = content };
            var leftHeight = ProfileDetailsUI.AddFact(row, first.Key, first.Value, 0, 0, columnWidth);
            var rightHeight = ProfileDetailsUI.AddFact(row, second.Key, second.Value, columnWidth + gap, 0, columnWidth);
            row.Height = Math.Max(leftHeight, rightHeight);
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

            if (!ProfileValidator.TryGetWebsite(value, out var address))
            {
                AddPlayerFact(content, "Website", value, width);
                return;
            }

            var row = new Panel { Width = width, Parent = content };
            ProfileDetailsUI.AddText(row, "Website", 0, 0, width, GameService.Content.DefaultFont14, ProfileDetailsUI.HeadingColor, 22);
            var button = SparkViewUI.AddButton(row, "Open website", 0, 26, 150, 32);
            button.BasicTooltipText = address.AbsoluteUri;
            button.Click += (s, e) => OpenWebsite(address.AbsoluteUri);
            var hostHeight = ProfileDetailsUI.AddText(row, address.Host, 164, 30, width - 164, GameService.Content.DefaultFont16, SparkViewUI.SecondaryTextColor);
            row.Height = Math.Max(62, 30 + hostHeight);
        }

        private static void OpenWebsite(string value)
        {
            if (!ProfileValidator.TryGetWebsite(value, out var address))
                return;

            try
            {
                Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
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
