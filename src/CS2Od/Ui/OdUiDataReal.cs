using CS2Od;

namespace CS2Od.Ui
{
    /// <summary>The real data: the running OD recorder's service (CS2Od.OdService.Instance, null until OdRecorderSystem exists).</summary>
    public sealed class OdUiDataReal : OdUiDataService
    {
        public OdUiDataReal() : base("real", () => OdService.Instance) { }

        /// <summary>True when the real OD module is running.</summary>
        public static bool Available => OdService.Instance != null;
    }
}
