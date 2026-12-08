using System;
using System.Collections.Generic;

namespace SmartSearch
{
    /// <summary>
    /// Cold-start prior: commonly used native Grasshopper components win ties against rarely used
    /// ones (e.g. "slider" -> Number Slider, "dc" -> Divide Curve) until personal history takes over.
    /// </summary>
    public static class Popularity
    {
        // Ordered roughly by how often they appear in typical definitions.
        private static readonly string[] Ranked =
        {
            // tier 1
            "Number Slider", "Panel", "Point", "Curve", "Brep", "Surface", "Geometry", "Mesh", "Boolean Toggle",
            "Construct Point", "Deconstruct Point", "Line", "Polyline", "Circle", "Rectangle", "Divide Curve",
            "Move", "Rotate", "Scale", "List Item", "Series", "Range", "Flatten Tree", "Graft Tree", "Extrude",
            "Loft", "Offset Curve", "Unit Z", "Unit X", "Unit Y", "Amplitude", "Multiplication", "Addition",
            "Division", "Subtraction", "Expression", "Construct Domain", "Remap Numbers", "XY Plane",
            "Evaluate Curve", "Curve Closest Point", "Closest Point", "Area", "Length", "Distance",
            // tier 2
            "Button", "Value List", "Integer", "Number", "Text", "Vector 2Pt", "Unit Vector", "Construct Plane",
            "Deconstruct Plane", "Plane Normal", "Mirror", "Orient", "Divide Length", "Divide Distance",
            "Join Curves", "Explode", "End Points", "Interpolate", "Nurbs Curve", "Polygon", "Arc", "Arc 3Pt",
            "Boundary Surfaces", "Cap Holes", "Brep Join", "Solid Union", "Solid Difference", "Solid Intersection",
            "Region Union", "Region Difference", "Pipe", "Sweep1", "Sweep2", "Volume", "Contour", "Brep | Plane",
            "Curve | Curve", "Brep | Brep", "Curve | Plane", "Divide Surface", "Evaluate Surface", "Isotrim",
            "Surface Closest Point", "Deconstruct Brep", "Bounding Box", "Polygon Center", "Discontinuity",
            "List Length", "Shift List", "Cull Pattern", "Cull Index", "Dispatch", "Sort List", "Reverse List",
            "Merge", "Entwine", "Partition List", "Explode Tree", "Tree Branch", "Simplify Tree", "Path Mapper",
            "Weave", "Repeat Data", "Duplicate Data", "Cross Reference", "Bounds", "Random", "Jitter",
            "Larger Than", "Smaller Than", "Equality", "Stream Filter", "Pick'n'Choose", "Gate And", "Gate Or",
            "Gate Not", "Evaluate", "Graph Mapper", "Gradient", "Colour Swatch", "Custom Preview", "Relay",
            "Data Dam", "Text Tag", "Text Tag 3D", "Populate 2D", "Populate 3D", "Populate Geometry", "Voronoi",
            "Delaunay Mesh", "Mesh Brep", "Scale NU", "Project", "Shatter", "Split", "Trim with Brep",
            "Trim with Region", "Fillet", "Extend Curve", "Offset Surface", "Rebuild Curve", "Polyline Collapse",
            "Average", "Mass Addition", "Absolute", "Round", "Negative", "Modulus", "Power", "Square Root",
            "Sine", "Cosine", "Pi", "Degrees", "Radians", "Concatenate", "Text Join", "Text Split", "Format",
            "Insert Items", "Replace Items", "Sub List", "Split List", "Cull Nth", "Item Index", "Member Index",
            "Python Script", "GhPython Script", "C# Script", "VB Script", "Data", "Param Viewer", "Point List",
            "Rotate 3D", "Rotate Axis", "Move Away From", "Plane Origin", "Align Plane", "Rotate Plane",
            "Deconstruct Vector", "Vector XYZ", "Cross Product", "Dot Product", "Reverse", "Flip Curve", "Box 2Pt",
            "Center Box", "Domain Box", "Sphere", "Cylinder", "Cone", "Extrude Point", "Extrude Linear",
            "Surface Split", "Surface Frames", "Curve Frames", "Perp Frames", "Horizontal Frames", "Tangent Lines",
            "Line SDL", "Line 2Pt", "Point On Curve", "Curve Middle", "Join", "Deconstruct Mesh", "Construct Mesh",
            "Mesh Join", "Weld", "Unweld", "Bake", "Geometry Pipeline", "Timer", "Trigger", "Number Slider"
        };

        private static Dictionary<string, double> _scores;

        /// <summary>0..1 prior for a native component name (0 if not listed).</summary>
        public static double Of(string name)
        {
            if (_scores == null)
            {
                Dictionary<string, double> d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < Ranked.Length; i++)
                {
                    if (d.ContainsKey(Ranked[i])) continue;
                    d[Ranked[i]] = i < 45 ? 1.0 : 0.6;
                }
                _scores = d;
            }
            double s;
            return _scores.TryGetValue(name ?? "", out s) ? s : 0;
        }
    }
}
