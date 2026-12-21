using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CS2PingOptimizer;

/// <summary>Small vector-rendered country flag. No emoji fonts or external image downloads required.</summary>
public sealed class CountryFlag : FrameworkElement
{
    public static readonly DependencyProperty CountryCodeProperty = DependencyProperty.Register(
        nameof(CountryCode), typeof(string), typeof(CountryFlag),
        new FrameworkPropertyMetadata("UN", FrameworkPropertyMetadataOptions.AffectsRender));

    public string CountryCode { get => (string)GetValue(CountryCodeProperty); set => SetValue(CountryCodeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var bounds = new Rect(0, 0, w, h);
        dc.PushClip(new RectangleGeometry(bounds, 2, 2));
        var white = Brushes.White;
        var red = new SolidColorBrush(Color.FromRgb(210, 42, 55));
        var blue = new SolidColorBrush(Color.FromRgb(30, 65, 135));
        var navy = new SolidColorBrush(Color.FromRgb(20, 34, 65));
        var green = new SolidColorBrush(Color.FromRgb(25, 130, 75));
        var gold = new SolidColorBrush(Color.FromRgb(250, 205, 65));
        void Rect(double x, double y, double rw, double rh, Brush b) => dc.DrawRectangle(b, null, new Rect(x*w, y*h, rw*w, rh*h));
        void H3(Brush a, Brush b, Brush c) { Rect(0,0,1,1d/3,a); Rect(0,1d/3,1,1d/3,b); Rect(0,2d/3,1,1d/3,c); }
        void V3(Brush a, Brush b, Brush c) { Rect(0,0,1d/3,1,a); Rect(1d/3,0,1d/3,1,b); Rect(2d/3,0,1d/3,1,c); }
        switch ((CountryCode ?? "UN").ToUpperInvariant())
        {
            case "NL": H3(red, white, blue); break;
            case "DE": H3(Brushes.Black, red, gold); break;
            case "FR": V3(blue, white, red); break;
            case "IT": V3(green, white, red); break;
            case "IE": V3(green, white, new SolidColorBrush(Color.FromRgb(255,135,45))); break;
            case "AT": H3(red, white, red); break;
            case "PL": Rect(0,0,1,.5,white); Rect(0,.5,1,.5,red); break;
            case "ES": Rect(0,0,1,.25,red); Rect(0,.25,1,.5,gold); Rect(0,.75,1,.25,red); break;
            case "SE": case "FI":
                Rect(0,0,1,1, CountryCode=="SE" ? blue : white);
                Rect(.30,0,.13,1, CountryCode=="SE" ? gold : blue);
                Rect(0,.42,1,.17, CountryCode=="SE" ? gold : blue); break;
            case "GB":
                Rect(0,0,1,1,blue);
                dc.DrawLine(new Pen(white,h*.28),new Point(0,0),new Point(w,h));
                dc.DrawLine(new Pen(white,h*.28),new Point(w,0),new Point(0,h));
                dc.DrawLine(new Pen(red,h*.12),new Point(0,0),new Point(w,h));
                dc.DrawLine(new Pen(red,h*.12),new Point(w,0),new Point(0,h));
                Rect(.40,0,.20,1,white); Rect(0,.36,1,.28,white);
                Rect(.445,0,.11,1,red); Rect(0,.425,1,.15,red); break;
            case "US":
                Rect(0,0,1,1,white); for(int i=0;i<7;i++) Rect(0,(i*2+1)/13d,1,1d/13,red);
                Rect(0,0,.48,.54,blue); break;
            case "BR":
                Rect(0,0,1,1,green); dc.DrawGeometry(gold,null,new RectangleGeometry(new Rect(w*.2,h*.22,w*.6,h*.56),2,2));
                dc.DrawEllipse(blue,null,new Point(w*.5,h*.5),w*.19,h*.19); break;
            case "JP":
                Rect(0,0,1,1,white); dc.DrawEllipse(red,null,new Point(w*.5,h*.5),w*.18,h*.31); break;
            case "KR":
                Rect(0,0,1,1,white); dc.DrawEllipse(red,null,new Point(w*.5,h*.5),w*.17,h*.22);
                dc.DrawEllipse(blue,null,new Point(w*.5,h*.59),w*.17,h*.13); break;
            case "IN":
                Rect(0,0,1,1,white); Rect(0,0,1,1d/3,new SolidColorBrush(Color.FromRgb(255,145,45)));
                Rect(0,2d/3,1,1d/3,green); dc.DrawEllipse(blue,new Pen(blue,1),new Point(w*.5,h*.5),w*.08,h*.08); break;
            case "SG":
                Rect(0,0,1,.5,red); Rect(0,.5,1,.5,white); dc.DrawEllipse(white,null,new Point(w*.22,h*.25),w*.12,h*.17); dc.DrawEllipse(red,null,new Point(w*.26,h*.23),w*.11,h*.16); break;
            case "TR":
                Rect(0,0,1,1,red); dc.DrawEllipse(white,null,new Point(w*.38,h*.5),w*.19,h*.25); dc.DrawEllipse(red,null,new Point(w*.43,h*.5),w*.15,h*.21); break;
            case "AE":
                Rect(0,0,.25,1,red); Rect(.25,0,.75,1,green); Rect(.25,1d/3,.75,1d/3,white); Rect(.25,2d/3,.75,1d/3,Brushes.Black); break;
            case "ZA":
                Rect(0,0,1,1,red); Rect(0,.5,1,.5,blue); Rect(0,.39,1,.22,gold);
                dc.PushTransform(new ScaleTransform(w, h)); dc.DrawGeometry(green,null,Geometry.Parse("M 0,0.1 L 0.55,0.5 L 0,0.9 L 0.16,0.9 L 0.73,0.5 L 0.16,0.1 Z")); dc.Pop(); break;
            case "AU": case "NZ": case "HK": case "TW": case "DK": case "NO":
                Rect(0,0,1,1, CountryCode=="HK" ? red : CountryCode=="TW" ? red : blue);
                if (CountryCode=="HK") { for(int i=0;i<5;i++) dc.DrawEllipse(white,null,new Point(w*(.5+Math.Cos(i*1.256)*.12),h*(.5+Math.Sin(i*1.256)*.12)),w*.07,h*.09); }
                else if (CountryCode=="TW") { Rect(0,0,.5,.55,blue); dc.DrawEllipse(white,null,new Point(w*.25,h*.27),w*.09,h*.12); }
                else { Rect(0,0,.5,.5,blue); Rect(.19,0,.12,.5,white); Rect(0,.18,.5,.14,white); Rect(.22,0,.06,.5,red); Rect(0,.22,.5,.06,red); }
                break;
            default:
                Rect(0,0,1,1,navy); dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(80,100,135)),null,new Point(w/2,h/2),w*.22,h*.22); break;
        }
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(90,255,255,255)), .7), bounds, 2, 2);
    }
}