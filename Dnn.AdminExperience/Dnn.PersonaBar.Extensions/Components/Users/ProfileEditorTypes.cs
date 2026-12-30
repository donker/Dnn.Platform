// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace Dnn.PersonaBar.Users.Components
{
    using System;
    using System.Collections.Generic;

    using DotNetNuke.Entities.Profile;
    using DotNetNuke.Entities.Users;

    /// <summary>Maps supported Web Forms profile editors to their native equivalents.</summary>
    public static class ProfileEditorTypes
    {
        private static readonly Dictionary<string, string> SupportedEditors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DotNetNuke.UI.WebControls.TextEditControl, DotNetNuke"] = "text",
            ["DotNetNuke.UI.WebControls.MultiLineTextEditControl, DotNetNuke"] = "multiline",
            ["DotNetNuke.UI.WebControls.IntegerEditControl, DotNetNuke"] = "integer",
            ["DotNetNuke.UI.WebControls.TrueFalseEditControl, DotNetNuke"] = "boolean",
            ["DotNetNuke.UI.WebControls.CheckEditControl, DotNetNuke"] = "boolean",
            ["DotNetNuke.UI.WebControls.DnnCountryAutocompleteControl, DotNetNuke"] = "country",
            ["DotNetNuke.UI.WebControls.DNNCountryEditControl, DotNetNuke"] = "country",
            ["DotNetNuke.UI.WebControls.DNNRegionEditControl, DotNetNuke"] = "region",
            ["DotNetNuke.UI.WebControls.DNNLocaleEditControl, DotNetNuke"] = "locale",
            ["DotNetNuke.Web.UI.WebControls.DnnTimeZoneEditControl, DotNetNuke.Web"] = "timezone",
            ["DotNetNuke.Web.UI.WebControls.DnnImageEditControl, DotNetNuke.Web"] = "image",
        };

        /// <summary>Gets the native editor name, or null when the editor is not supported.</summary>
        /// <param name="editorType">The assembly-qualified editor type from the data type list.</param>
        /// <returns>The native editor name, or null.</returns>
        public static string GetNativeEditor(string editorType)
        {
            return editorType != null && SupportedEditors.TryGetValue(editorType, out var editor) ? editor : null;
        }

        /// <summary>Determines whether any property needs the legacy editor.</summary>
        /// <param name="properties">The applicable profile properties.</param>
        /// <param name="editorType">Resolves a data type ID to its configured editor.</param>
        /// <param name="showVisibility">Whether visibility controls are displayed.</param>
        /// <returns>True if the native editor cannot represent the profile.</returns>
        public static bool RequiresLegacyEditor(
            IEnumerable<ProfilePropertyDefinition> properties,
            Func<int, string> editorType,
            bool showVisibility)
        {
            if (showVisibility)
            {
                return true;
            }

            foreach (var property in properties)
            {
                if (GetNativeEditor(editorType(property.DataType)) == null || !string.IsNullOrEmpty(property.ValidationExpression))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Formats the display name against proposed values without modifying the cached user.</summary>
        /// <param name="user">The target user.</param>
        /// <param name="changes">The proposed property values.</param>
        /// <param name="format">The configured display name format.</param>
        /// <returns>The formatted display name.</returns>
        public static string GetDisplayName(UserInfo user, IEnumerable<ProfilePropertyDefinition> changes, string format)
        {
            var candidate = new UserInfo { UserID = user.UserID, Username = user.Username, Profile = new UserProfile() };
            foreach (ProfilePropertyDefinition property in user.Profile.ProfileProperties)
            {
                candidate.Profile.ProfileProperties.Add(property.Clone());
            }

            foreach (var property in changes)
            {
                candidate.Profile.SetProfileProperty(property.PropertyName, property.PropertyValue);
            }

            candidate.UpdateDisplayName(format);
            return candidate.DisplayName;
        }
    }
}
