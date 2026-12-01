using System.Collections.Generic;

namespace rp.spark.Models
{
    // Extra facts / details on a secondary page on profiles. Still heavy WIP and these fields might change.
    public class ProfileDetails
    {
        public string PersonalityType { get; set; } = "Hidden";

        public string Age { get; set; } = string.Empty;

        public string Birthday { get; set; } = string.Empty;

        public string Height { get; set; } = string.Empty;

        public string Build { get; set; } = string.Empty;

        public string Aliases { get; set; } = string.Empty;

        public string Home { get; set; } = string.Empty;

        public string Birthplace { get; set; } = string.Empty;

        public string Languages { get; set; } = string.Empty;

        public List<ProfileCustomField> CustomFields { get; set; } = new List<ProfileCustomField>();

        public ProfilePlayerInformation PlayerInformation { get; set; } = new ProfilePlayerInformation();
    }

    public class ProfileCustomField
    {
        public string Name { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;
    }

    public class ProfilePlayerInformation
    {
        public string TimeZone { get; set; } = string.Empty;

        public string Availability { get; set; } = string.Empty;

        public string Languages { get; set; } = string.Empty;

        public string Website { get; set; } = string.Empty;

        public ProfilePlayerInformation Copy()
        {
            return new ProfilePlayerInformation
            {
                TimeZone = TimeZone?.Trim() ?? string.Empty,
                Availability = Availability?.Trim() ?? string.Empty,
                Languages = Languages?.Trim() ?? string.Empty,
                Website = Website?.Trim() ?? string.Empty
            };
        }
    }
}
