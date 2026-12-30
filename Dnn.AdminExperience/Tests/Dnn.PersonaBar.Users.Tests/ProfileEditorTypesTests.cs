// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace Dnn.PersonaBar.Users.Tests
{
    using Dnn.PersonaBar.Users.Components;
    using Dnn.PersonaBar.Library.Attributes;
    using Dnn.PersonaBar.Users.Services;
    using DotNetNuke.Entities.Profile;
    using DotNetNuke.Entities.Users;
    using DotNetNuke.Web.Api;
    using NUnit.Framework;

    [TestFixture]
    public class ProfileEditorTypesTests
    {
        [TestCase("DotNetNuke.UI.WebControls.TextEditControl, DotNetNuke", "text")]
        [TestCase("DotNetNuke.Web.UI.WebControls.DnnImageEditControl, DotNetNuke.Web", "image")]
        [TestCase("DotNetNuke.UI.WebControls.DnnCountryAutocompleteControl, DotNetNuke", "country")]
        [TestCase("DotNetNuke.UI.WebControls.DNNRegionEditControl, DotNetNuke", "region")]
        [TestCase("DotNetNuke.UI.WebControls.DNNLocaleEditControl, DotNetNuke", "locale")]
        [TestCase("DotNetNuke.Web.UI.WebControls.DnnTimeZoneEditControl, DotNetNuke.Web", "timezone")]
        [TestCase("DotNetNuke.UI.WebControls.MultiLineTextEditControl, DotNetNuke", "multiline")]
        [TestCase("Custom.TextEditControl, Custom", null)]
        [TestCase("UseSystemType", null)]
        [TestCase(null, null)]
        public void ResolvesOnlyKnownEditorTypes(string editorType, string expected)
        {
            Assert.That(ProfileEditorTypes.GetNativeEditor(editorType), Is.EqualTo(expected));
        }

        [Test]
        public void UsesLegacyEditorForUnsupportedTypeOrVisibility()
        {
            var properties = new[] { new ProfilePropertyDefinition(0) { DataType = 1 } };
            const string textEditor = "DotNetNuke.UI.WebControls.TextEditControl, DotNetNuke";

            Assert.That(ProfileEditorTypes.RequiresLegacyEditor(properties, _ => textEditor, false), Is.False);
            Assert.That(ProfileEditorTypes.RequiresLegacyEditor(properties, _ => "Custom.Editor, Custom", false), Is.True);
            Assert.That(ProfileEditorTypes.RequiresLegacyEditor(properties, _ => textEditor, true), Is.True);
            properties[0].ValidationExpression = "^[a-z]+$";
            Assert.That(ProfileEditorTypes.RequiresLegacyEditor(properties, _ => textEditor, false), Is.True);
        }

        [Test]
        public void FormatsDisplayNameUsingProposedValuesWithoutMutatingUser()
        {
            var user = new UserInfo { UserID = 5, Username = "user", Profile = new UserProfile() };
            user.Profile.ProfileProperties.Add(new ProfilePropertyDefinition(0) { PropertyName = "FirstName", PropertyValue = "Before" });
            user.Profile.ProfileProperties.Add(new ProfilePropertyDefinition(0) { PropertyName = "LastName", PropertyValue = "Person" });
            var changes = new[] { new ProfilePropertyDefinition(0) { PropertyName = "FirstName", PropertyValue = "After" } };

            var result = ProfileEditorTypes.GetDisplayName(user, changes, "[FIRSTNAME] [LASTNAME] ([USERNAME])");

            Assert.That(result, Is.EqualTo("After Person (user)"));
            Assert.That(user.FirstName, Is.EqualTo("Before"));
        }

        [Test]
        public void ProfileEndpointsRequireManageProfilePermissionAndWritesRequireAntiforgery()
        {
            var read = typeof(UsersProfileController).GetMethod(nameof(UsersProfileController.GetProfile));
            var write = typeof(UsersProfileController).GetMethod(nameof(UsersProfileController.UpdateProfile));
            var readPermission = (AdvancedPermissionAttribute)System.Attribute.GetCustomAttribute(read, typeof(AdvancedPermissionAttribute));
            var writePermission = (AdvancedPermissionAttribute)System.Attribute.GetCustomAttribute(write, typeof(AdvancedPermissionAttribute));

            Assert.That(readPermission.Permission, Is.EqualTo(Constants.ManageProfile));
            Assert.That(writePermission.Permission, Is.EqualTo(Constants.ManageProfile));
            Assert.That(System.Attribute.IsDefined(write, typeof(ValidateAntiForgeryTokenAttribute)), Is.True);
            Assert.That(System.Attribute.IsDefined(typeof(UsersProfileController), typeof(MenuPermissionAttribute)), Is.True);
        }
    }
}
