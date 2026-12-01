using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using rp.spark.Models;

namespace rp.spark.Services
{
    public class ProfileValidator
    {
        public ProfileValidationResult Validate(CharacterProfile profile)
        {
            var result = new ProfileValidationResult();

            if (profile == null)
            {
                result.AddError("Profile missing!");
                return result;
            }

            if (profile.SchemaVersion != 1)
                result.AddError("Profile schema is invalid.");

            if (string.IsNullOrWhiteSpace(profile.ProfileName))
                result.AddError("Profile name is required.");

            if (profile.ProfileName?.Length > ProfileLimits.MaxProfileNameLength)
                result.AddError("Profile name is too long.");

            if (profile.CharacterName?.Length > ProfileLimits.MaxOfficialCharacterNameLength)
                result.AddError("Character name is too long.");

            if (profile.AccountName?.Length > ProfileLimits.MaxAccountNameLength)
                result.AddError("Account name is too long.");

            if (profile.DisplayName?.Length > ProfileLimits.MaxDisplayNameLength)
                result.AddError("Display name is too long.");

            if (profile.Pronouns?.Length > ProfileLimits.MaxPronounsLength)
                result.AddError("Pronouns are too long.");

            if (profile.Race?.Length > ProfileLimits.MaxRaceLength)
                result.AddError("Race is too long.");

            if (profile.CustomRace?.Length > ProfileLimits.MaxCustomRaceLength)
                result.AddError("Custom race is too long.");

            if (profile.Profession?.Length > ProfileLimits.MaxProfessionLength)
                result.AddError("Profession is too long.");

            if (profile.Specialization?.Length > ProfileLimits.MaxProfessionLength)
                result.AddError("Specialization is too long.");

            if (profile.CustomProfession?.Length > ProfileLimits.MaxProfessionLength)
                result.AddError("Custom profession is too long.");

            if (!Enum.IsDefined(typeof(ProfileExperience), profile.Experience))
                result.AddError("Experience selection is invalid.");

            if ((profile.Preferences & ~ProfilePreferenceFlags.All) != 0)
                result.AddError("Preferences selection is invalid.");

            if ((profile.Themes & ~ProfileThemeFlags.All) != 0)
                result.AddError("Themes selection is invalid.");

            if ((profile.Styles & ~ProfileStyleFlags.All) != 0)
                result.AddError("Styles selection is invalid.");

            if (profile.KnownFor?.Length > ProfileLimits.MaxKnownForLength)
                result.AddError("Known For is too long.");

            if (profile.Description?.Length > ProfileLimits.MaxDescriptionLength)
                result.AddError("Description is too long.");

            if (profile.Currently?.Length > ProfileLimits.MaxCurrentlyLength)
                result.AddError("Currently info is too long.");

            if (profile.OutOfCharacterInfo?.Length > ProfileLimits.MaxOutOfCharacterInfoLength)
                result.AddError("Other information is too long.");

            if (profile.AtAGlance != null && profile.AtAGlance.Count > ProfileLimits.MaxAtAGlanceEntries)
                result.AddError($"At a glance can contain {ProfileLimits.MaxAtAGlanceEntries} total entries. Please fix your JSON to remove extras from the file.");

            foreach (var entry in profile.AtAGlance ?? Enumerable.Empty<AtAGlanceEntry>())
            {
                if (entry == null)
                {
                    result.AddError("At a glance entries are null. Please delete the profile in your local files to fix.");
                    continue;
                }

                if (entry.AssetId <= 0)
                    result.AddError("At a glance icon asset IDs must be positive numbers!");

                if (entry.Title?.Length > ProfileLimits.MaxAtAGlanceTitleLength)
                    result.AddError("At a glance title is too long.");

                if (entry.Description?.Length > ProfileLimits.MaxAtAGlanceDescriptionLength)
                    result.AddError("At a glance description is too long.");

                if (entry.Tooltip?.Length > ProfileLimits.MaxTooltipLength)
                    result.AddError("At a glance tooltip is too long.");
            }

            ValidateDetails(profile.Details, result);
            return result;
        }

        private static void ValidateDetails(ProfileDetails details, ProfileValidationResult result)
        {
            if (details == null)
                return;

            var personality = details.PersonalityType?.Trim() ?? "Hidden";
            if (personality.Length == 0)
                personality = "Hidden";

            if (!ProfileLabels.PersonalityOptions.Any(option => string.Equals(option.Key, personality, StringComparison.OrdinalIgnoreCase)))
                result.AddError("Personality selection is invalid.");

            ValidateShortText(details.Age, "Age", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Birthday, "Birthday", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Height, "Height", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Build, "Build", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Aliases, "Aliases", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Home, "Home", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Birthplace, "Birthplace", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(details.Languages, "Character languages", ProfileLimits.MaxProfileDetailLength, result);

            if (details.CustomFields?.Count > ProfileLimits.MaxCustomFields)
                result.AddError($"Profiles can contain up to {ProfileLimits.MaxCustomFields} custom fields.");

            foreach (var field in details.CustomFields ?? Enumerable.Empty<ProfileCustomField>())
            {
                if (field == null)
                {
                    result.AddError("A custom field is missing its name and value.");
                    continue;
                }

                ValidateShortText(field.Name, "Custom field name", ProfileLimits.MaxCustomFieldNameLength, result, true);
                ValidateShortText(field.Value, "Custom field value", ProfileLimits.MaxCustomFieldValueLength, result, true);
            }

            ValidatePlayerInformation(details.PlayerInformation, result);
        }

        public static void ValidatePlayerInformation(ProfilePlayerInformation information, ProfileValidationResult result)
        {
            if (information == null)
                return;

            ValidateShortText(information.TimeZone, "Time zone", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(information.Availability, "Availability", ProfileLimits.MaxPlayerAvailabilityLength, result);
            ValidateShortText(information.Languages, "Player languages", ProfileLimits.MaxProfileDetailLength, result);
            ValidateShortText(information.Website, "Website", ProfileLimits.MaxWebsiteLength, result);

            if (!string.IsNullOrWhiteSpace(information.Website) && !TryGetWebsite(information.Website, out _))
                result.AddError("Website must be a valid address.");
        }

        // Fix this later to be less strict maybe, UX feels bad
        public static bool TryGetWebsite(string value, out Uri address)
        {
            address = null;
            var text = value?.Trim() ?? string.Empty;
            if (text.Length == 0 || text.Any(char.IsWhiteSpace))
                return false;

            if (!Uri.TryCreate(text, UriKind.Absolute, out address))
                return false;

            return (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
                && !string.IsNullOrEmpty(address.Host)
                && string.IsNullOrEmpty(address.UserInfo);
        }

        private static void ValidateShortText(string value, string label, int maxLength, ProfileValidationResult result, bool required = false)
        {
            var text = value?.Trim() ?? string.Empty;
            if (required && text.Length == 0)
                result.AddError($"{label} is required.");

            if (text.Length > maxLength)
                result.AddError($"{label} must be {maxLength} characters or fewer.");

            if (text.Any(character => character < 32))
                result.AddError($"{label} is either on multiple lines or contains invalid characters.");
        }
    }
}
