using Microsoft.Graph;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    public interface IGraphServiceFactory
    {
        GraphServiceClient CreateClient(ClaimsPrincipal userEmail);
    }

}
