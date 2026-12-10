// AB Bridges - "Show Family" in the Create Deck window: Level 1 (or the first floor plan), the deck selected and zoomed to.
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ABBridgesRevit
{
    internal sealed class ShowDeckHandler : IExternalEventHandler
    {
        public ElementId Id = ElementId.InvalidElementId;

        public void Execute(UIApplication app)
        {
            try
            {
                UIDocument ud = app.ActiveUIDocument;
                Document doc = ud?.Document;
                Element e = doc?.GetElement(Id);
                if (e == null) return;
                var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                    .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan).ToList();
                View plan = plans.FirstOrDefault(v => v.Name == "Level 1") ?? plans.OrderBy(v => v.Name).FirstOrDefault();
                if (plan != null && ud.ActiveView.Id != plan.Id) ud.ActiveView = plan;
                ud.Selection.SetElementIds(new[] { Id });
                UIView uv = ud.GetOpenUIViews().FirstOrDefault(x => x.ViewId == ud.ActiveView.Id);
                BoundingBoxXYZ bb = e.get_BoundingBox(null);
                if (uv != null && bb != null)
                {
                    XYZ m = new XYZ(15, 15, 0);
                    uv.ZoomAndCenterRectangle(new XYZ(bb.Min.X, bb.Min.Y, 0) - m, new XYZ(bb.Max.X, bb.Max.Y, 0) + m);
                }
                else ud.ShowElements(Id);
            }
            catch { }
        }

        public string GetName() => "AB Bridges - Show Family";
    }

    internal static class ShowDeck
    {
        private static ShowDeckHandler _h;
        private static ExternalEvent _ev;

        // call inside a command (an external event is made there); the button of the Create Deck window raises it
        public static void Set(ElementId id)
        {
            try
            {
                if (_ev == null) { _h = new ShowDeckHandler(); _ev = ExternalEvent.Create(_h); }
                _h.Id = id;
                DeckProgress.SetShow(() => { try { _ev.Raise(); } catch { } });
            }
            catch { }
        }
    }
}
