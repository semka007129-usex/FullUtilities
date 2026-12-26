using System.Windows;
using System.Windows.Media;

namespace FullUtilities.UI;

/// <summary>Знаки левой панели. Общая сетка 24 × 24 DIP с полями под разный силуэт.</summary>
internal static class NavigationIcons
{
    public static DrawingImage Create(string id)
    {
        var face = Theme.Brush(id switch
        {
            "pcinfo" or "powershell.exe" => "B.NavBlue",
            "diagnostics" or "taskmanager" => "B.NavTeal",
            "antivirus" => "B.NavGreen",
            "memory" => "B.NavViolet",
            "apps" => "B.NavCoral",
            "dependencies" or "repair" => "B.NavGold",
            _ => "B.NavSlate"
        });
        var shade = Theme.Brush("B.NavShade");
        var glint = Theme.Brush("B.NavGlint");
        var ink = Theme.Brush("B.OnAccent");

        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            void Fill(Brush brush, string path) => dc.DrawGeometry(brush, null, Geometry.Parse(path));
            void Box(Brush brush, double x, double y, double w, double h, double r = 2) =>
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, w, h), r, r);
            void Line(Brush brush, string path, double width = 2) =>
                dc.DrawGeometry(null, new Pen(brush, width)
                {
                    StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
                }, Geometry.Parse(path));

            switch (id)
            {
                case "pcinfo":
                    Fill(face, "M10,16 H14 V20 H17 V22 H7 V20 H10 Z");
                    Fill(shade, "M10,16 H14 V20 H10 Z");
                    Box(face, 2, 3, 20, 15, 2.5);
                    Fill(shade, "M2,15 H22 Q22,18 19,18 H5 Q2,18 2,15 Z");
                    Line(glint, "M5,4.5 H13", 1);
                    Box(ink, 10.75, 6, 2.5, 2.5);
                    Line(ink, "M12,10.5 V13");
                    break;
                case "diagnostics":
                    Line(face, "M8,2 V22 M12,2 V22 M16,2 V22 M2,8 H22 M2,12 H22 M2,16 H22");
                    Box(face, 4, 4, 16, 16, 3);
                    Fill(shade, "M4,16 Q5,18 7,18 H17 Q19,18 20,16 Q20,20 17,20 H7 Q4,20 4,16 Z");
                    Line(glint, "M7,5.5 H15", 1);
                    Line(ink, "M6,12 H9 L11,8 L13,16 L15,12 H18", 1.8);
                    break;
                case "antivirus":
                    Fill(face, "M12,1.5 L21,5 V10 Q21,18 12,22.5 Q3,18 3,10 V5 Z");
                    Fill(shade, "M12,1.5 L21,5 V10 Q21,18 12,22.5 Z");
                    Line(glint, "M5,9 V6 L11,3.7", 1.3);
                    Line(ink, "M7.5,11 L10.5,14 L16.5,8", 2.2);
                    break;
                case "memory":
                    Fill(face, "M2,14 L5,5 Q5.4,4 7,4 H17 Q18.6,4 19,5 L22,14 V17 Q22,20 19,20 H5 Q2,20 2,17 Z");
                    Box(shade, 2, 12, 20, 8, 3);
                    Line(glint, "M5,10 L6.5,5.5 H14", 1.3);
                    Line(ink, "M6,16 H12");
                    Box(ink, 16, 14.5, 3, 3);
                    break;
                case "apps":
                    Box(face, 3, 3, 8, 8);
                    Box(face, 13, 3, 8, 8);
                    Box(face, 3, 13, 8, 8);
                    Box(shade, 3, 13, 8, 8);
                    Box(glint, 3, 3, 8, 8);
                    Line(face, "M14,14 L20,20 M14,20 L20,14", 2.5);
                    break;
                case "dependencies":
                    Fill(face, "M2,7 L12,2 L22,7 V17 L12,22 L2,17 Z");
                    Fill(shade, "M12,12 L22,7 V17 L12,22 Z");
                    Fill(glint, "M2,7 L12,2 L22,7 L12,12 Z");
                    Fill(ink, "M6,9 L16,4 L18,5 L8,10 V14 L6,13 Z");
                    break;
                case "taskmanager":
                    Box(face, 2, 11, 5, 10, 1.5);
                    Box(face, 9.5, 3, 5, 18, 1.5);
                    Box(face, 17, 7, 5, 14, 1.5);
                    Box(shade, 2, 11, 5, 10, 1.5);
                    Box(glint, 9.5, 3, 5, 4, 1.5);
                    break;
                case "repair":
                    Fill(face, "M10,10 Q8,1 18,2 L13.5,6.5 L17.5,10.5 L22,6 Q23,16 14,14 L7,21 A2.83,2.83 0 0 1 3,17 Z");
                    Fill(shade, "M12,12 L14,14 L7,21 A2.83,2.83 0 0 1 3,21 Z");
                    Line(glint, "M7,15 L10.5,11.5", 1.3);
                    Box(ink, 4, 18, 2, 2);
                    break;
                case "cmd.exe":
                    Box(face, 2, 4, 20, 16, 2.5);
                    Fill(shade, "M2,8 H22 V17 Q22,20 19,20 H5 Q2,20 2,17 Z");
                    Line(glint, "M5,6 H9", 1);
                    Line(ink, "M6,11 L9,14 L6,17 M12,17 H16", 1.8);
                    break;
                case "powershell.exe":
                    Fill(face, "M6,4 H22 Q23,4 22.7,5.5 L20,18 Q19.5,20 18,20 H2 Q1,20 1.3,18.5 L4,6 Q4.5,4 6,4 Z");
                    Fill(shade, "M1.5,18 L21,13 L20,18 Q19.5,20 18,20 H2 Q1,20 1.3,18.5 Z");
                    Line(glint, "M6,5.5 H14", 1);
                    Line(ink, "M9,8 L13,12 L7,16 M13,16 H16");
                    break;
                default:
                    Box(face, 3, 3, 18, 18, 4);
                    Line(ink, "M8,12 H16 M12,8 V16");
                    break;
            }
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
