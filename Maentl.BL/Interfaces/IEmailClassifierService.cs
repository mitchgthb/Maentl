using Maentl.DTO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    public interface IEmailClassifierService
    {
        string ClassifyWorkType(EmailActivityDto email);
        int EvaluateComplexity(EmailActivityDto email);
    }

}
