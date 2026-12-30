// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace Dnn.PersonaBar.Users.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Web.Http;

    using Dnn.PersonaBar.Library;
    using Dnn.PersonaBar.Library.Attributes;
    using Dnn.PersonaBar.Users.Components;
    using Dnn.PersonaBar.Users.Components.Contracts;
    using Dnn.PersonaBar.Users.Components.Dto;
    using DotNetNuke.Common;
    using DotNetNuke.Common.Lists;
    using DotNetNuke.Common.Utilities;
    using DotNetNuke.Entities.Modules;
    using DotNetNuke.Entities.Profile;
    using DotNetNuke.Entities.Users;
    using DotNetNuke.Instrumentation;
    using DotNetNuke.Security.Permissions;
    using DotNetNuke.Services.FileSystem;
    using DotNetNuke.Services.Localization;
    using DotNetNuke.Web.Api;
    using Microsoft.Extensions.DependencyInjection;

    [MenuPermission(MenuName = "Dnn.Users")]
    public class UsersProfileController : PersonaBarApiController
    {
        private const string ResourceFile = "~/DesktopModules/Admin/Security/App_LocalResources/Profile.ascx.resx";
        private static readonly ILog Logger = LoggerSource.Instance.GetLogger(typeof(UsersProfileController));

        private static ListController Lists => Globals.GetCurrentServiceProvider().GetRequiredService<ListController>();

        [HttpGet]
        [AdvancedPermission(MenuName = Components.Constants.MenuName, Permission = Components.Constants.ManageProfile)]
        public HttpResponseMessage GetProfile(int userId)
        {
            try
            {
                var user = Components.UsersController.GetUser(userId, this.PortalSettings, this.UserInfo, out var error);
                if (user == null)
                {
                    return this.Request.CreateErrorResponse(error.Key, error.Value);
                }

                if (!Components.UsersController.IsAdmin(this.PortalSettings))
                {
                    return this.Request.CreateErrorResponse(HttpStatusCode.Unauthorized, ErrorText("InSufficientPermissions"));
                }

                var properties = user.Profile.ProfileProperties.Where(p => !p.Deleted).OrderBy(p => p.ViewOrder).ToList();
                if (this.NeedsLegacyEditor(user, properties))
                {
                    return this.Request.CreateResponse(HttpStatusCode.OK, new { requiresLegacy = true, editProfileUrl = new UserDetailDto(user).EditProfileUrl });
                }

                var folder = FolderManager.Instance.GetUserFolder(user);
                var countries = Lists.GetListEntryInfoItems("Country").OrderBy(c => c.Text).ToList();
                var regions = countries.SelectMany(country => Lists.GetListEntryInfoItems("Region", "Country." + country.Value, this.PortalId)
                    .Select(region => new { country = country.EntryID.ToString(CultureInfo.InvariantCulture), value = region.EntryID.ToString(CultureInfo.InvariantCulture), label = region.Text })).ToList();
                var fields = properties.Select(p => new
                {
                    id = p.PropertyDefinitionId,
                    name = p.PropertyName,
                    category = Localized("ProfileProperties_" + p.PropertyCategory + ".Header", p.PropertyCategory),
                    categoryKey = p.PropertyCategory,
                    label = Localized("ProfileProperties_" + p.PropertyName + ".Text", p.PropertyName),
                    help = Localization.GetString("ProfileProperties_" + p.PropertyName + ".Help", ResourceFile),
                    value = p.PropertyValue ?? string.Empty,
                    type = GetEditor(p),
                    p.Required,
                    p.Length,
                    p.ValidationExpression,
                }).ToList();

                var files = FolderManager.Instance.GetFiles(folder, true)
                    .Where(f => FolderPermissionController.HasFolderPermission(f.PortalId, f.Folder, "READ")
                        && Globals.ImageFileTypes.Split(',').Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                    .Select(f => new { value = f.FileId.ToString(CultureInfo.InvariantCulture), label = f.Folder + f.FileName }).ToList();

                return this.Request.CreateResponse(HttpStatusCode.OK, new
                {
                    requiresLegacy = false,
                    fields,
                    countries = countries.Select(c => new { value = c.EntryID.ToString(CultureInfo.InvariantCulture), label = c.Text, code = c.Value }),
                    regions,
                    locales = LocaleController.Instance.GetLocales(this.PortalId).Values.Select(l => new { value = l.Code, label = l.Text }),
                    timezones = TimeZoneInfo.GetSystemTimeZones().Select(t => new { value = t.Id, label = t.DisplayName }),
                    files,
                    folder = folder.FolderPath,
                    isHostFolder = user.IsSuperUser,
                    imageExtensions = Globals.ImageFileTypes,
                });
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                return this.Request.CreateErrorResponse(HttpStatusCode.InternalServerError, ErrorText("ProfileSettingsError"));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AdvancedPermission(MenuName = Components.Constants.MenuName, Permission = Components.Constants.ManageProfile)]
        public HttpResponseMessage UpdateProfile(UpdateUserProfileContract request)
        {
            try
            {
                if (request?.Values == null)
                {
                    return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                }

                var user = Components.UsersController.GetUser(request.UserId, this.PortalSettings, this.UserInfo, out var error);
                if (user == null)
                {
                    return this.Request.CreateErrorResponse(error.Key, error.Value);
                }

                if (!Components.UsersController.IsAdmin(this.PortalSettings))
                {
                    return this.Request.CreateErrorResponse(HttpStatusCode.Unauthorized, ErrorText("InSufficientPermissions"));
                }

                var properties = user.Profile.ProfileProperties.Where(p => !p.Deleted).ToList();
                if (this.NeedsLegacyEditor(user, properties))
                {
                    return this.Request.CreateErrorResponse(HttpStatusCode.Conflict, ErrorText("ProfileChanged"));
                }

                var changes = new ProfilePropertyDefinitionCollection();
                foreach (var item in request.Values)
                {
                    var property = properties.SingleOrDefault(p => p.PropertyDefinitionId == item.Key);
                    if (property == null)
                    {
                        return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                    }

                    var value = item.Value ?? string.Empty;
                    if (property.Length > 0 && value.Length > property.Length)
                    {
                        return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                    }

                    var editor = GetEditor(property);
                    if (value != property.PropertyValue && !string.IsNullOrEmpty(value))
                    {
                        if (editor == "locale" && !LocaleController.Instance.GetLocales(this.PortalId).ContainsKey(value))
                        {
                            return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                        }

                        if (editor == "timezone" && !TimeZoneInfo.GetSystemTimeZones().Any(z => z.Id == value))
                        {
                            return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                        }

                        if (editor == "integer" && !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                        {
                            return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                        }

                        if (editor == "boolean" && !bool.TryParse(value, out _))
                        {
                            return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidValues"));
                        }
                    }

                    if (editor == "image" && !string.IsNullOrEmpty(value) && value != property.PropertyValue)
                    {
                        if (!int.TryParse(value, out var fileId))
                        {
                            return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidImage"));
                        }

                        var file = FileManager.Instance.GetFile(fileId, true);
                        var folder = FolderManager.Instance.GetUserFolder(user);
                        if (file == null || file.PortalId != folder.PortalID
                            || !file.Folder.StartsWith(folder.FolderPath, StringComparison.OrdinalIgnoreCase)
                            || !FolderPermissionController.HasFolderPermission(file.PortalId, file.Folder, "READ")
                            || !Globals.ImageFileTypes.Split(',').Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                        {
                            return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileInvalidImage"));
                        }
                    }

                    var change = property.Clone();
                    change.PropertyValue = value;
                    changes.Add(change);
                }

                var displayName = string.IsNullOrEmpty(this.PortalSettings.Registration.DisplayNameFormat)
                    ? user.DisplayName
                    : ProfileEditorTypes.GetDisplayName(user, changes, this.PortalSettings.Registration.DisplayNameFormat);

                if (this.PortalSettings.Registration.RequireUniqueDisplayName)
                {
                    var users = (List<UserInfo>)DotNetNuke.Security.Membership.MembershipProvider.Instance().GetUsersBasicSearch(this.PortalId, 0, 2, "DisplayName", true, "DisplayName", displayName);
                    if (users.Any(u => u.UserID != user.UserID))
                    {
                        return this.Request.CreateErrorResponse(HttpStatusCode.BadRequest, ErrorText("ProfileDisplayNameNotUnique"));
                    }
                }

                if (user.UserID == this.PortalSettings.AdministratorId)
                {
                    DataCache.ClearPortalCache(this.PortalId, true);
                }

                user.DisplayName = displayName;
                ProfileController.UpdateUserProfile(user, changes);
                return this.Request.CreateResponse(HttpStatusCode.OK, new { Success = true });
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                return this.Request.CreateErrorResponse(HttpStatusCode.InternalServerError, ErrorText("ProfileSettingsError"));
            }
        }

        private static string GetEditor(ProfilePropertyDefinition property)
        {
            return ProfileEditorTypes.GetNativeEditor(Lists.GetListEntryInfo("DataType", property.DataType)?.TextNonLocalized);
        }

        private static string Localized(string key, string fallback)
        {
            var value = Localization.GetString(key, ResourceFile);
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        private static string ErrorText(string key) => Localization.GetString(key, Components.Constants.LocalResourcesFile);

        private bool NeedsLegacyEditor(UserInfo user, IEnumerable<ProfilePropertyDefinition> properties)
        {
            var showVisibility = user.UserID == this.UserInfo.UserID
                && Convert.ToBoolean(UserModuleBase.GetSetting(this.PortalId, "Profile_DisplayVisibility"), CultureInfo.InvariantCulture);
            return ProfileEditorTypes.RequiresLegacyEditor(properties, id => Lists.GetListEntryInfo("DataType", id)?.TextNonLocalized, showVisibility);
        }
    }
}
