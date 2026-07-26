using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;

namespace BusbarAutomation.SolidWorks
{
    internal sealed class SolidWorksConnection : IDisposable
    {
        private SolidWorksConnection(SldWorks application)
        {
            Application = application;
            ProcessId = application.GetProcessID();
            Revision = application.RevisionNumber();
        }

        public SldWorks Application { get; private set; }
        public int ProcessId { get; private set; }
        public string Revision { get; private set; }

        public static SolidWorksConnection ConnectToRunning()
        {
            var runningProcessIds = new HashSet<int>(
                Process.GetProcessesByName("SLDWORKS").Select(process => process.Id));

            if (runningProcessIds.Count == 0)
            {
                throw new InvalidOperationException(
                    "SolidWorks is not running. Start SolidWorks 2024, wait for its main window, and retry.");
            }

            var applicationType = Type.GetTypeFromProgID("SldWorks.Application");
            var application = applicationType == null
                ? null
                : Activator.CreateInstance(applicationType) as SldWorks;
            if (application == null)
            {
                throw new InvalidOperationException("SolidWorks COM automation is not registered.");
            }

            var processId = application.GetProcessID();
            if (!runningProcessIds.Contains(processId))
            {
                throw new InvalidOperationException(
                    "The COM connection did not resolve to a SolidWorks process that was already running.");
            }

            return new SolidWorksConnection(application);
        }

        public void Dispose()
        {
            if (Application != null && Marshal.IsComObject(Application))
            {
                Marshal.FinalReleaseComObject(Application);
                Application = null;
            }
        }
    }
}
