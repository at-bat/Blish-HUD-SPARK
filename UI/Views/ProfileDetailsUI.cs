using Blish_HUD;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using MonoGame.Extended.BitmapFonts;
using rp.spark.Models;
using rp.spark.UI.Controls;
using System.Collections.Generic;
using System.Linq;

namespace rp.spark.UI.Views
{
    // Keep the two Details pages consistent with the rest of the profile window.
    internal static class ProfileDetailsUI
    {
        private static readonly Dictionary<string, int> PersonalityIcons = new Dictionary<string, int>
        {
            { "Unpredictable", 157039 },
            { "Captivating", 157034 },
            { "Noble", 157037 },
            { "Barbaric", 157030 },
            { "Brute", 157031 },
            { "Honorable", 157035 },
            { "Militant", 157036 },
            { "Diplomatic", 157033 },
            { "Scoundrel", 157038 },
            { "Charming", 157032 }
        };
        public static readonly Color HeadingColor = new Color(255, 233, 180);

        public static bool AddPersonality(Container parent, string personality, int x = 0, int y = 0)
        {
            var label = ProfileLabels.GetPersonalityLabel(personality);
            if (label == "Don't show")
                return false;

            var icon = new AssetIcon
            {
                Location = new Point(x + 27, y),
                Size = new Point(60, 60),
                BasicTooltipText = label,
                Parent = parent
            };
            icon.SetAssetId(PersonalityIcons[label]);

            new Label
            {
                Text = label,
                Font = GameService.Content.DefaultFont16,
                HorizontalAlignment = HorizontalAlignment.Center,
                Location = new Point(x, y + 64),
                Size = new Point(115, 26),
                Parent = parent
            };
            return true;
        }

        public static int AddText(Container parent, string text, int x, int y, int width, BitmapFont font, Color color, int lineHeight = 24)
        {
            var lines = ProfileViewerView.WrapTextLines(text, width, font).ToArray();
            foreach (var line in lines)
            {
                var label = SparkViewUI.AddLabel(parent, line, x, y, width, lineHeight, font, color);
                label.WrapText = false;
                y += lineHeight;
            }

            return lines.Length * lineHeight;
        }

        public static int AddFact(Container parent, string title, string value, int x, int y, int width)
        {
            if (string.IsNullOrWhiteSpace(value))
                return 0;

            var headingHeight = AddText(parent, title, x, y, width, GameService.Content.DefaultFont14, HeadingColor, 22);
            var valueHeight = AddText(parent, value.Trim(), x, y + headingHeight, width, GameService.Content.DefaultFont16, Color.White);
            return headingHeight + valueHeight + 8;
        }

        public static void AddHeading(FlowPanel parent, string title, int width)
        {
            SparkFormLayout.AddLabel(parent, title, width, 28, GameService.Content.DefaultFont18, HeadingColor, true);
        }
    }
}
