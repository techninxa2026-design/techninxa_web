namespace Techninxa.Manpower;

public static class ManpowerAttendanceHours {
    public static bool TryTotal(bool present, decimal regular, decimal overtime, out decimal total) {
        total=0;
        if(regular<0||regular>8||overtime<0||overtime>16)return false;
        total=regular+overtime;
        return 
            regular*2==decimal.Truncate(regular*2)&&overtime*2==decimal.Truncate(overtime*2)&&
            (overtime==0||regular==8)&&(present||total==0);
    }
    public static bool TryLegacyTotal(bool present,decimal hours,out decimal total) {
        total=hours;
        return hours>=0&&hours<=24&&hours*2==decimal.Truncate(hours*2)&&(present||hours==0);
    }
}
