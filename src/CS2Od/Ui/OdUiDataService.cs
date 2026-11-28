using System;
using CS2Od;

namespace CS2Od.Ui
{
    /// <summary>IOdUiData over a CS2Od.OdService: the filter JSON becomes the very query dictionary of OdService's query reads.</summary>
    public class OdUiDataService : IOdUiData
    {
        private readonly Func<OdService> _service;
        private readonly string _source;

        public OdUiDataService(string source, Func<OdService> service)
        {
            _source = source;
            _service = service;
        }

        public string Source => _source;

        private string Run(Func<OdService, string> call)
        {
            return OdUiQuery.Guard(() =>
            {
                OdService s = _service();
                if (s == null)
                    throw new OdUnavailable("the OD module is not running (no city is loaded yet)");
                return call(s);
            });
        }

        public string Days() => Run(s => s.Days());
        public string Cities() => Run(s => s.Cities());
        public string Matrix(string filterJson) => Run(s => s.Matrix(OdUiQuery.Parse(filterJson)));
        public string Spider(string filterJson) => Run(s => s.Spider(OdUiQuery.Parse(filterJson)));
        public string Compare(string filterJson) => Run(s => s.Compare(OdUiQuery.Parse(filterJson)));
        public string Status() => Run(s => s.Status());
        public string SetRecorder(string requestJson) => Run(s => s.Set(OdUiQuery.Parse(requestJson)));
    }
}
