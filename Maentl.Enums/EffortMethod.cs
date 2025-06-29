using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.Enums
{
    public enum EffortMethod
    {
        Manual = 0,
        OutlookParser = 1,
        FileCheckIn = 2,
        CalendarParser = 3,
        EmailEstimation = 4,
        SharePointSync = 5,
        Automatic = 6
    }
}
