using Maentl.BL.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Graph;
using System.Security.Claims;
using Microsoft.Identity.Web;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Services
{
    public class GraphServiceFactory : IGraphServiceFactory
    {
        private readonly ITokenAcquisition _tokenAcquisition;

        public GraphServiceFactory(ITokenAcquisition tokenAcquisition)
        {
            _tokenAcquisition = tokenAcquisition;
        }

        public GraphServiceClient CreateClient(ClaimsPrincipal userEmail)
        {
            //var user = _httpContextAccessor.HttpContext?.User;

            if (userEmail == null)
            {
                throw new InvalidOperationException("User context is not available.");
            }

            return new GraphServiceClient(new DelegateAuthenticationProvider(async request =>
            {
                var scopes = new[] { "https://graph.microsoft.com/.default" };

                // Specify the correct overload explicitly by providing null for optional parameters
                var accessToken = await _tokenAcquisition.GetAccessTokenForUserAsync(
                    scopes,
                    authenticationScheme: null,
                    tenantId: null,
                    userFlow: null,
                    user: userEmail);

                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            }));
        }
    }

}
