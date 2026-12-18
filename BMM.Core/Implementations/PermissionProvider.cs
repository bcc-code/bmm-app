using System.Linq;
using BMM.Api.Implementation.Models;
using BMM.Core.Implementations.Security;

namespace BMM.Core.Implementations
{
    public class PermissionProvider : IFeaturePreviewPermission, IDeveloperPermission
    {
        private readonly IUserStorage _userStorage;

        private User User => _userStorage.GetUser();

        public PermissionProvider(IUserStorage userStorage)
        {
            _userStorage = userStorage;
        }

        /// <summary>
        /// Roles are only filled in by <see cref="PostLoginActions.CurrentUserLoader"/> from the API response;
        /// the OIDC claims path never sets them. A user stored without roles must read as "no permissions"
        /// rather than throwing on every permission check.
        /// </summary>
        private IEnumerable<string> Roles => User?.Roles ?? Enumerable.Empty<string>();

        public bool IsFeaturePreviewEnabled()
        {
            return Roles.Contains("ROLE_FEATURE_PREVIEW") || Roles.Contains("ROLE_ADMINISTRATOR");
        }

        public bool IsBmmDeveloper()
        {
            #if DEBUG
                return true;
            #endif

            return Roles.Contains("ROLE_ADMINISTRATOR");
        }
    }
}
