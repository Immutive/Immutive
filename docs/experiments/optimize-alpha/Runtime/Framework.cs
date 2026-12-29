using System.ComponentModel;
using System.Globalization;
using System.Numerics;

namespace Immutive.Optimize;

/// <summary>Infrastructure for measured specializations of selected .NET methods.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class FrameworkSite(string name)
{
    private readonly Meter meter = new(name);

    /// <summary>Only canonical complete Gregorian dates under the invariant provider use the fast path.</summary>
    public bool Date(string? s, string? format, IFormatProvider? provider, DateTimeStyles style, out DateTime value, ref int seen)
    {
        if (!meter.Enabled)
        {
            meter.Block(ref seen);
            return DateTime.TryParseExact(s,format,provider,style,out value);
        }
        if (!ReferenceEquals(provider,CultureInfo.InvariantCulture) || style!=DateTimeStyles.None ||
            s is not {Length:10} || format is not ("yyyy/MM/dd" or "yyyy-MM-dd" or "yyyy/M/d" or "yyyy-M-d"
                or "yyyy'/'M'/'d" or "M'/'d" or "M/d"))
        {
            meter.Bypass();
            return DateTime.TryParseExact(s,format,provider,style,out value);
        }
        bool use=meter.Choose(out long stamp);
        value=default;
        bool found;
        // M consumes at most two digits. With a third digit the separator
        // cannot match. Never synthesize a date with an implicit year.
        if (use && format[0]=='M' && char.IsAsciiDigit(s[0]) && char.IsAsciiDigit(s[1]) && char.IsAsciiDigit(s[2]))
            found=false;
        else if (use && format[0]=='y' && DateDigits(s,format[4]=='-' ? '-' : '/',out value))
            found=true;
        else found=DateTime.TryParseExact(s,format,provider,style,out value);
        if (stamp!=0) meter.Record(stamp,use,ref seen);
        return found;
    }

    private static bool DateDigits(string s,char sep,out DateTime result)
    {
        result=default;
        if (s[4]!=sep || s[7]!=sep) return false;
        int y=0, m=0, d=0;
        for (int i=0;i<10;i++)
        {
            if (i is 4 or 7) continue;
            int digit=s[i]-'0';
            if ((uint)digit>9) return false;
            if (i<4) y=y*10+digit;
            else if (i<7) m=m*10+digit;
            else d=d*10+digit;
        }
        if (y==0 || m is <1 or >12 || d<1 || d>DateTime.DaysInMonth(y,m)) return false;
        result=new DateTime(y,m,d);
        return true;
    }

    private static readonly BigInteger[] Powers = Enumerable.Range(0,29).Select(i=>BigInteger.Pow(10,i)).ToArray();

    /// <summary>Specialize commonly repeated powers of ten, preserving negative exponent exceptions.</summary>
    public BigInteger Pow(BigInteger value, int exponent, ref int seen)
    {
        if (!meter.Enabled)
        {
            meter.Block(ref seen);
            return BigInteger.Pow(value,exponent);
        }
        if ((uint)exponent>=Powers.Length || value!=10)
        {
            meter.Bypass();
            return BigInteger.Pow(value,exponent);
        }
        bool use=meter.Choose(out long stamp);
        var result=use ? Powers[exponent] : BigInteger.Pow(value,exponent);
        if (stamp!=0) meter.Record(stamp,use,ref seen);
        return result;
    }
}
