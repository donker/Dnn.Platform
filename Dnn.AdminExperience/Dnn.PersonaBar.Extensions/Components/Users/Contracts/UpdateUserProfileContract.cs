// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace Dnn.PersonaBar.Users.Components.Contracts
{
    using System.Collections.Generic;

    /// <summary>A request to update profile property values.</summary>
    public class UpdateUserProfileContract
    {
        /// <summary>Gets or sets the target user ID.</summary>
        public int UserId { get; set; }

        /// <summary>Gets or sets the changed property values, keyed by definition ID.</summary>
        public IDictionary<int, string> Values { get; set; }
    }
}
