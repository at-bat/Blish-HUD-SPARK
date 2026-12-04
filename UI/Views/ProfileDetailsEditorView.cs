using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Microsoft.Xna.Framework;
using rp.spark.Models;
using rp.spark.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace rp.spark.UI.Views
{
    // Short character facts and optional shared player details
    public class ProfileDetailsEditorView : View
    {
        private const int FormWidth = WindowBuilder.FormContentWidth;
        private const int ColumnGap = 30;
        private const int ColumnWidth = (FormWidth - ColumnGap) / 2;
        private readonly ProfileEditorSession _session;
        private readonly List<KeyValuePair<TextBox, Func<string>>> _bindings = new List<KeyValuePair<TextBox, Func<string>>>();
        private readonly List<ProfileCustomField> _customDraft = new List<ProfileCustomField>();
        private FlowPanel _form;
        private FlowPanel _customRows;
        private Panel _personalityPreview;
        private Dropdown _personality;
        private Checkbox _useGlobal;
        private StandardButton _addCustom;
        private Label _customCount;
        private Label _status;
        private string _draftProfileId;
        private bool _isRefreshing;

        public ProfileDetailsEditorView(ProfileEditorSession session)
        {
            _session = session;
        }

        protected override void Build(Container buildPanel)
        {
            if (!_session.State.CanEditProfile)
            {
                ProfileEditorUI.ShowUnavailableMessage(buildPanel);
                return;
            }

            _bindings.Clear();
            _draftProfileId = null;
            _form = SparkFormLayout.AddVerticalStack(buildPanel, 0, 0, FormWidth + 20, 500, 6, true);
            var personalityRow = new Panel { Width = FormWidth, Height = 142, Parent = _form };
            SparkViewUI.AddLabel(personalityRow, "Personality Type", 0, 0, 130, 35);
            _personality = SparkViewUI.AddDropdown(personalityRow, ProfileLabels.PersonalityOptions.Select(option => option.Value), "Don't show", 130, 0, 240);
            _personality.ValueChanged += (s, e) =>
            {
                if (_isRefreshing)
                    return;

                _session.Details.PersonalityType = ProfileLabels.ParsePersonality(_personality.SelectedItem);
                RefreshPersonality();
            };
            _personalityPreview = new Panel { Location = new Point(FormWidth - 115, 0), Width = 115, Height = 95, Parent = personalityRow };

            SparkViewUI.AddLabel(personalityRow, "Character Details", 0, 40, FormWidth - 140, 28, GameService.Content.DefaultFont18, ProfileDetailsUI.HeadingColor, true);
            var row = SparkFormLayout.AddRow(personalityRow, FormWidth, 68, ColumnGap);
            row.Location = new Point(0, 74);
            AddField(row, "Age", () => _session.Details.Age, value => _session.Details.Age = value, "35, adult, etc.");
            AddField(row, "Aliases", () => _session.Details.Aliases, value => _session.Details.Aliases = value, "Other names you go by");
            row = SparkFormLayout.AddRow(_form, FormWidth, 68, ColumnGap);
            AddField(row, "Birthday", () => _session.Details.Birthday, value => _session.Details.Birthday = value, "Summer, etc.");
            AddField(row, "Home", () => _session.Details.Home, value => _session.Details.Home = value, "Rata Sum, Black Citadel, etc.");
            row = SparkFormLayout.AddRow(_form, FormWidth, 68, ColumnGap);
            AddField(row, "Height", () => _session.Details.Height, value => _session.Details.Height = value, "6'7\", 69cm, tall, etc.");
            AddField(row, "Birthplace", () => _session.Details.Birthplace, value => _session.Details.Birthplace = value, "Where'd they come from?'");
            row = SparkFormLayout.AddRow(_form, FormWidth, 68, ColumnGap);
            AddField(row, "Build", () => _session.Details.Build, value => _session.Details.Build = value, "Slim, chubby, muscular, etc.");
            AddField(row, "Character Languages", () => _session.Details.Languages, value => _session.Details.Languages = value, "Languages your character speaks");

            ProfileDetailsUI.AddHeading(_form, "Additional Details", FormWidth);
            var customActions = SparkFormLayout.AddRow(_form, FormWidth, 32, 15);
            _addCustom = SparkFormLayout.AddButton(customActions, "Add custom field", 165, 30);
            _customCount = SparkFormLayout.AddLabel(customActions, string.Empty, 300, 30, null, SparkViewUI.SecondaryTextColor);
            _addCustom.Click += (s, e) =>
            {
                if (_customDraft.Count >= ProfileLimits.MaxCustomFields)
                    return;

                _customDraft.Add(new ProfileCustomField());
                BuildCustomRows();
            };
            _customRows = SparkFormLayout.AddAutoStack(_form, FormWidth, 8);

            var playerHeader = SparkFormLayout.AddRow(_form, FormWidth, 30, 20);
            SparkFormLayout.AddLabel(playerHeader, "Player Information", FormWidth - 310, 28, GameService.Content.DefaultFont18, ProfileDetailsUI.HeadingColor, true);
            _useGlobal = SparkFormLayout.AddCheckbox(playerHeader, "Use account-wide information", false, 290, 28);
            _useGlobal.BasicTooltipText = "Shared and per-profile Player Information are saved separately. Switching this keeps both sets of values.";
            _useGlobal.CheckedChanged += (s, e) =>
            {
                if (!_isRefreshing)
                    _session.SetUseGlobalPlayerInformation(e.Checked);
            };
            row = SparkFormLayout.AddRow(_form, FormWidth, 68, ColumnGap);
            AddField(row, "Time Zone", () => _session.PlayerInformation.TimeZone, value => _session.PlayerInformation.TimeZone = value, "Eastern / UTC-5");
            AddField(row, "Player Languages", () => _session.PlayerInformation.Languages, value => _session.PlayerInformation.Languages = value, "English");
            row = SparkFormLayout.AddRow(_form, FormWidth, 68, 0);
            AddField(row, "Availability", () => _session.PlayerInformation.Availability, value => _session.PlayerInformation.Availability = value, "Weekends and some weeknights", FormWidth, ProfileLimits.MaxPlayerAvailabilityLength);
            row = SparkFormLayout.AddRow(_form, FormWidth, 68, 0);
            AddField(row, "Website", () => _session.PlayerInformation.Website, value => _session.PlayerInformation.Website = value, "https://getspark.fyi", FormWidth, ProfileLimits.MaxWebsiteLength);

            _status = ProfileEditorUI.AddSaveFooter(buildPanel, _session);
            _session.ProfileChanged += HandleProfileChanged;
            _session.StatusChanged += HandleStatusChanged;
            RefreshFromSession();
        }

        private void AddField(FlowPanel row, string title, Func<string> getValue, Action<string> setValue, string placeholder, int width = ColumnWidth, int maxLength = ProfileLimits.MaxProfileDetailLength)
        {
            var group = SparkFormLayout.AddAutoStack(row, width, 0);
            SparkFormLayout.AddLabel(group, title, width, 20);
            var box = SparkFormLayout.AddTextBox(group, string.Empty, placeholder, width, 30, maxLength);
            var counter = ProfileEditorUI.AddCharacterCounter(group, box.Text, maxLength, width);
            _bindings.Add(new KeyValuePair<TextBox, Func<string>>(box, getValue));
            box.TextChanged += (s, e) =>
            {
                ProfileEditorUI.UpdateCharacterCounter(counter, box.Text, maxLength);
                if (!_isRefreshing)
                    setValue(box.Text?.Trim() ?? string.Empty);
            };
        }

        private void RefreshFromSession()
        {
            _isRefreshing = true;
            try
            {
                _personality.SelectedItem = ProfileLabels.GetPersonalityLabel(_session.Details.PersonalityType);
                _useGlobal.Checked = _session.Profile.UseGlobalPlayerInformation;
                foreach (var binding in _bindings)
                    binding.Key.Text = binding.Value() ?? string.Empty;

                if (!string.Equals(_draftProfileId, _session.Profile.ProfileId, StringComparison.Ordinal))
                {
                    _draftProfileId = _session.Profile.ProfileId;
                    _customDraft.Clear();
                    foreach (var field in _session.Details.CustomFields ?? Enumerable.Empty<ProfileCustomField>())
                    {
                        if (field != null)
                            _customDraft.Add(new ProfileCustomField { Name = field.Name, Value = field.Value });
                    }

                    BuildCustomRows();
                }

                RefreshPersonality();
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        private void RefreshPersonality()
        {
            foreach (var child in _personalityPreview.Children.ToArray())
                child.Dispose();

            ProfileDetailsUI.AddPersonality(_personalityPreview, _session.Details.PersonalityType);
        }

        private void BuildCustomRows()
        {
            var scrollOffset = _form.VerticalScrollOffset;
            _customRows.HeightSizingMode = SizingMode.Standard;
            using (_form.SuspendLayoutContext())
            using (_customRows.SuspendLayoutContext())
            {
                foreach (var child in _customRows.Children.ToArray())
                    child.Dispose();

                for (var index = 0; index < _customDraft.Count; index += 2)
                {
                    var row = SparkFormLayout.AddRow(_customRows, FormWidth, 128, ColumnGap);
                    AddCustomField(row, _customDraft[index], index);
                    if (index + 1 < _customDraft.Count)
                        AddCustomField(row, _customDraft[index + 1], index + 1);
                }
            }

            _customRows.RecalculateLayout();
            _customRows.Height = ControlUtil.GetControlBounds(_customRows.Children.ToArray()).Y;
            _form.RecalculateLayout();

            var scrollbar = _form.Parent.Children.OfType<Scrollbar>().FirstOrDefault(control => control.AssociatedContainer == _form);
            if (scrollbar != null)
            {
                scrollbar.RecalculateLayout();
                var contentHeight = ControlUtil.GetControlBounds(_form.Children.Where(child => child.Visible).ToArray()).Y;
                var scrollRange = Math.Max(0, contentHeight - _form.ContentRegion.Height);
                var distance = 0f;
                if (scrollRange > 0)
                    distance = scrollOffset / (float)scrollRange;

                scrollbar.ScrollDistance = distance;
            }
            _addCustom.Enabled = _customDraft.Count < ProfileLimits.MaxCustomFields;
            _customCount.Text = $"{_customDraft.Count} / {ProfileLimits.MaxCustomFields} fields";
        }

        private void AddCustomField(FlowPanel row, ProfileCustomField field, int index)
        {
            var card = new Panel { Width = ColumnWidth, Height = 128, Parent = row };
            SparkViewUI.AddLabel(card, $"Field {index + 1}", 0, 0, 255, 24, GameService.Content.DefaultFont12, SparkViewUI.SecondaryTextColor);
            var remove = SparkViewUI.AddButton(card, "Remove", ColumnWidth - 74, 0, 74, 24);
            var name = SparkFormLayout.AddTextBox(card, field.Name, "Field name", ColumnWidth, 30, ProfileLimits.MaxCustomFieldNameLength);
            name.Location = new Point(0, 27);
            var nameCounter = ProfileEditorUI.AddCharacterCounter(card, name.Text, ProfileLimits.MaxCustomFieldNameLength, ColumnWidth);
            nameCounter.Location = new Point(0, 57);
            var value = SparkFormLayout.AddTextBox(card, field.Value, "Value", ColumnWidth, 30, ProfileLimits.MaxCustomFieldValueLength);
            value.Location = new Point(0, 79);
            var valueCounter = ProfileEditorUI.AddCharacterCounter(card, value.Text, ProfileLimits.MaxCustomFieldValueLength, ColumnWidth);
            valueCounter.Location = new Point(0, 109);
            name.TextChanged += (s, e) =>
            {
                ProfileEditorUI.UpdateCharacterCounter(nameCounter, name.Text, ProfileLimits.MaxCustomFieldNameLength);
                if (_isRefreshing)
                    return;

                field.Name = name.Text;
                ApplyCustomFields();
            };
            value.TextChanged += (s, e) =>
            {
                ProfileEditorUI.UpdateCharacterCounter(valueCounter, value.Text, ProfileLimits.MaxCustomFieldValueLength);
                if (_isRefreshing)
                    return;

                field.Value = value.Text;
                ApplyCustomFields();
            };
            remove.Click += (s, e) =>
            {
                _customDraft.Remove(field);
                ApplyCustomFields();
                BuildCustomRows();
            };
        }

        private void ApplyCustomFields()
        {
            _session.Details.CustomFields = _customDraft
                .Where(field => !string.IsNullOrWhiteSpace(field.Name) || !string.IsNullOrWhiteSpace(field.Value))
                .Select(field => new ProfileCustomField { Name = field.Name?.Trim() ?? string.Empty, Value = field.Value?.Trim() ?? string.Empty })
                .ToList();
        }

        private void HandleProfileChanged()
        {
            SparkUiThread.Queue(() =>
            {
                if (_form?.Parent != null)
                    RefreshFromSession();
            });
        }

        private void HandleStatusChanged(string text)
        {
            SparkUiThread.Queue(() =>
            {
                if (_status?.Parent != null)
                    _status.Text = text ?? string.Empty;
            });
        }

        protected override void Unload()
        {
            _session.ProfileChanged -= HandleProfileChanged;
            _session.StatusChanged -= HandleStatusChanged;
            _form = null;
        }
    }
}
