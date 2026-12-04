using System;
using UnityEngine;

// A native seat can be attached to the control rig while the avatar is drawn
// from the VRM skin rig. Apply each rendered correction to the seat exactly once.
internal sealed class ChibiSeatCushion
{
    readonly Animator actor;
    Transform target,moved;
    Vector3 originalPosition,correctedPosition;
    MeshRenderer shell;
    readonly AnimatorOverrideController controller;
    readonly AnimationClip edgeClip;
    AnimationClip previousClip;
    bool edgePose,hidden;

    public ChibiSeatCushion(Animator animator){
        actor=animator;
        controller=actor.runtimeAnimatorController as AnimatorOverrideController;
        if(controller)foreach(var clip in controller.animationClips)
            if(clip && clip.name=="PET_SIT_05"){edgeClip=clip;break;}
    }
    public void SetDirectSeat(bool value){
        if(value && shell && shell.enabled){shell.enabled=false;hidden=true;}
        if(!value && hidden){if(shell)shell.enabled=true;hidden=false;}
        if(value==edgePose || !controller || !edgeClip)return;
        // The macaron clip reclines into the thick animated prop. At the
        // taskbar use the native cross-legged edge clip in the same state.
        const string macaron="KawaiiMacaronMotion02";
        if(value)previousClip=controller[macaron];
        controller[macaron]=value ? edgeClip : previousClip;
        edgePose=value;
    }
    // The upper surface of the blue shell is .64-.66 local units high over
    // the center seat area. The fruit and icing above it do not bear weight.
    public Vector3 SeatTop {get{return target.TransformPoint(new Vector3(0f,.65f,0f));}}

    // sharedassets0.assets, macaron (path ID 354). The shipped mesh has no
    // CPU vertex buffer. These 897 convex-hull vertices preserve the support
    // of all 35411 imported points in all directions, at 1/16384 local units.
    static readonly Vector3[] macaronHull=MacaronHull();
    static Vector3[] MacaronHull(){
        var data=Convert.FromBase64String(
            "3f+YF6NCvvKYF1hB3f+4GXVB+fK4GTBA3f/VGwVAIOaYF4Q9QfPVG8c+3f+fHbM+lOa4GW08g/OfHXs93f/jHn09f9qYF003IOfVGxk7v/PjHkw8" +
            "TtCYF+8uJ9u4GVE28MeYF74kI9G4GRou89vVGyA1ouefHeE568i4GRYkJ9LVGxUtr9yfHQc0GOjjHsM4ucGYFxwZBvQpIOg63f91IVg6XPR1ITY5" +
            "o+gpIHQ3W93jHgUzyfTAIhQ3Tel1Ids1FtOfHScsJd4pINgxIerAItkzHcrVG0oj8dPjHkwrGt91IWgwz8K4GakY8tQpIEsqT+DAIpkuKtZ1IRIp" +
            "tNfAIoknXwt1ITY53f8pIBI8tQspIOg6/AvjHkw8GBcpIHQ3OQyfHXs9oxfjHsM4egzVG8c+GhifHeE5wgy4GTBAYCLjHgUzmxjVGxk7/QyYF1hB" +
            "DCOfHQc0KBm4GW08yCPVGyA1lSS4GVE2PSWYF003mS64GRoulC3VGxUtpSyfHScspNDAIu0e1c51ISIgZc0pIBkhN8zjHuIhNsufHY4iJMTVGxwY" +
            "XMWfHZsXesbjHiUXyccpIJoWYsl1IfEVB8Z1IeAKVcQpIDcL8cLjHn0LwcGfHboLdsDVG/wLDb+4GUQM5b2YF38MmryYF1//yL24GV//OL/VG1//" +
            "5b2YF0DyDb+4GXvy8MeYFwHaz8K4GRXm68i4GajadsDVG8PyJMTVG6LmHcrVG3TbisCfHV//wcGfHQXzv8HjHl//XMWfHSPnKsMpIF//8cLjHkHz" +
            "OuG5CMNBcOXCCMFDJd83CLtA4BCaCAZH3Bz3B3BDxiR1B2A/QDhaCH8v7kB0B+cj6kl1BxcIJEqtBy774kl8Bsf3gUk2Bin0XkhCB/Tsc0L9B+vd" +
            "LD2gBl7VEjewBw/N0TDrB8fGbiulB7vCcCj9BcbAc0a7BlsWqUgKCkEPBUeyC2wULUpoC2ID7kmsDJkAsEXLDOAXK0VdDHwZb0AlDF0j0zwPCtAp" +
            "dDnACQsuZjlgDMwthzXKDM0xbTCcC+02bTBaDLg2KTLSCcY1niuDClA7fxn5CaJEoP+kCphIxPqxClNIm/MQCdNH4vWzC/ZHGPtYDBZI+v+/DD9I" +
            "/Oq6C6tFsOztCx9GoOc+DUlEzQGqDFNI7wPeC7RIlAdYDHtIMA3dCtZHqxUkDINFed7vDNg/MOQQDO9CP9TyC4A6ts+eDJU2182ODSQ0/LoRDZ0X" +
            "Grc6DEwHTbY5DKgCSbYQDAP/9rYRCzsI6rYMC8j3xbdyCoDxb7cPCrgLNrcdC9sJhripCwkRyLsEDFcbD8ZiCnksbMdyCw0uWcYCDHksYcRBDIAp" +
            "A8DFC74jmL+mCz0jqUgh80HvBUd68RbqQ0m+8Wb1LUrD8SD77kmA8On9vknz78b7bkmx70/+sEVg8KLmK0XO8Abl5UPC77bjb0AG8Sbb0zwd87LU" +
            "dDls83fQQDjS9APPZjnM8LbQhzVh8LXMbTCP8ZXHbTDR8MrHKTJZ87zIniuo8jLDfxky8+C54BCS9Hy3MA1O8qy2qxUH8f+4lAfT8Ae2Ih468Ee8" +
            "ayEm8bq95RjA7w667wNN8c61zQGB8C+2+v9r8EO2oP+I8uq1xPp68i+2GPvU8Gy24vV48Yy2m/Mb9K+2/Opy8de4sOw/8WS4oOft7zm6ed498Kq+" +
            "MOQb8ZO7OuFy9L+8P9Q68QLEts+O8O3HbMe58XXQWcYp8QnSD8bK8grSA8Bn8cTaYcTq8ALV182d71/KLzWK74DMebZY9fUCt7m49EMVPrda9lgK" +
            "9s929T83R8tl9i4z6Op59zdGbeyD95tGafP79h1I8ANB9oNJhhTq9qdG1hg89g1FcCgv97w9biuG9cg70TBA9bs3Ejd79XMxLD2L9iQpc0Iu9Zcg" +
            "cOVp9MG6Jd/09Me9OdEC9RzGKMe69V3QCrje9hDvebbUB477t7lyCD/pPrfRBir09s+1B0PHR8vGBlXL6OqzBUu4beyoBei3afMwBmW28APqBv+0" +
            "OdEpCGY4KMdxByUuKbpRCHQWCrhNBnIP1hjvBnW5hhRCBtu33Bw19RK7xiS29SK/7kC49Zva6km29Wv2JEp+9VQD4kmv9rsGgUn29lkKXkjp9Y4R" +
            "c0Zx9ifomL+G8UXbyLsn8SvjKbra9A7o/Loa8OXmhriD8XrtNrcO8qf0Grfx8Db3b7cc88ry9rYb8kf2Tbbz8Nv7SbYb8X//6rYg8roGxbe58gMN" +
            "rbig880Rybg38sIRmMMW9EMqdMd38gsv4MGy8gsnVL1H8dMeH7w78GQbaMmx8UQxZ8eM8G8uV9ue8iZANwgk8d9IyBCU8epH9f408IZJxfv87/RI" +
            "7/Zt8cpIP+x/8atGA+R68MhDW9268FdA29v+8J4/Hs8h8FA2WO1M8E5Gvi5v8DE4ejHt79M1MShZ8Yc9AiqU8Vg8YzXz7/QxqTSA8dkz8jaR8MUw" +
            "fT+28Hkl8kGR8K8gdkZH8B8UCkaG8McWIkml8HsIjUnc8K8EMUkc8/0L9UOJ8XAdmkD/8/cj1yQL8wpAcB7x8uFCCyDU8BRC5SBH8GRBhxzv75lD" +
            "7hu978BDFhkh8PtEcMkg8CQxdLc68VYKc7jp8aAQa7hO8YwPmrnL8AgTrbiLCbXsybj1CsDsc7hDC+LtmMMWCT/UdMe1CnfP4MF6CnfXVL3kC6/f" +
            "H7zxDB7jdLfyCy30a7jeC/bumrlhDHrraMl6Cz7NHs8LDTLIcMkLDV7NZ8eeDBPQV9uNCly+O/ORCHG2NwgHDKO1yBCXC5i29f73DPy07/a9C7m1" +
            "P+ysC9e3A+SwDLq6FhkLDYe5cB46CqG71yQgCnm+AiqXCyvCqTSrC6nKMSjTC/vAvi69DFHGejE+Da/ICyBXDG+85SDlDB697htvDcO6hxw8Dem6" +
            "fT91DAnZ8jabDL3NmkAtCYva9UOhCxLhMUkPCoXyjUlQDNP5CkamDLvnLzWhDQIy5RhsDXVEayEFDMhAIh7yDDxC+fJ04/Q/lOZ04zE8QfNW4Ys+" +
            "IOdW4d06g/ON30A93f+N33c+oueN36U5v/NH3hA8GOhH3oc4BvQD3aw63f8D3dc7o+gD3Tg3XPS32/o43f+32xw6Tem32581yfRs2tg23f9s2vA3" +
            "Ieps2p0zMvVg2cg03f9g2dU18Opg2asxq/VO2Gky3etO2G8vPPYx14wv3f8x138w+uwx174s6fY01iYs3f801ggtTe401oop9vcN1eAmXPAN1ZIk" +
            "Ffkp1D0hj/Ip1EMfxPpg08cY3fVg00sXsfwH0xoP3v8H02oPo/kH0y0OXOkN1dMgjOwp1AwcV/Fg0+AU0/YH06wMXuY01kwlceQx1y0o0+JO2Joq" +
            "e+Fg2Z0sT+Bs2l0uGt+32ywwJd4D3ZsxW91H3soyr9yN38sz89tW4eM0J9t04xY2f9qU5RA3J9JW4dosI9F0494t68h049oj8MeU5YEkHcpW4Q4j" +
            "z8J0420YJMRW4eEX5b2U5UIMDb904wcMmryU5SP/yL104yP/dsBW4cAL5b2U5QTyOL9W4SP/Db904z7ydsBW4YbyucGU5Wblz8J049nlJMRW4Wbm" +
            "68h042za8MeU5cTZHcpW4TnbI9F042jQTtCU5ZPPJ9JW4W3RJ9t04zHIf9qU5TXH89tW4WLJIOaU5f7AlOZ04xXC3f+U5eC7vvKU5Su93f904w29" +
            "+fJ041O+QfNW4bu/3f+N38+/IOdW4WnDg/ON3wfBoueN36HEv/NH3jfC3f8D3XDCr9yN33vKGOhH3r/FBvQD3ZrDFtON31zSW91H3n3LXPS320zF" +
            "3f9s2lfGo+gD3Q/HNsuN3/TbyfRs2m7H3f9g2XHI8dNH3jbTJd4D3avMTem326fIXMWN3+fmMvVg2X7JN8xH3qDc8tQD3TfUIeps2qnKGt+32xrO" +
            "wcGN38jyq/VO2N3LesZH3l7nZc0D3WrdKta323DV8Opg2ZvMT+Bs2unPPPYx17nO3f801j7R3etO2NfOe+Fg2anRtNds2vnW1c6322De6fY01h/S" +
            "+uwx14nR0+JO2KzTMdlg2XbY9vcN1WfX3v8p1F7cTe401rzUceQx1xjWFfkp1AjdXPAN1bXZxPpg03/l3v8H09zupNBs2pXf59pO2CzaXuY01vrY" +
            "j/Ip1APfZNJg2cDg9twx1zzcXOkN1XPdZtRO2Bjiat801q/e09Yx17fj3fVg0/zmjOwp1DriOOMN1X3itdk01qTlsfwH0yzvCwMH0yzv3v9g0/7k" +
            "o/kH0xnwV/Fg02bpR+cp1I3m+ARg03/lGQYH0xnw0/YH05rxpgYp1Ajd3v8N1Z/W3wlg0/zmxQcN1WfXLt4N1aHoYe1g06fs6QgH05rxLA0p1APf" +
            "0gg01h/S3f8x18fNZA5g02bpYAsH06HzXw8N1bXZfwkx17nO3f9O2NzKLxMp1DribhE01rzUEApO2N3LW/QH06HzWhJg06fsYBYN1XPdwRIx14nR" +
            "iQpg2X7JdBgp1I3mXRk01vrY3xNO2NfO8gps2m7H3f+32yrEgxwN1X3iShsx1xjWzBRg2ZvMXwu320zFUiA01q/e6RxO2KzTmhVs2qnKtQsD3ZrD" +
            "3f9H3gXBxSIx1zzcQR5g2anRbxa326fI/AtH3jfC1SRO2CzabB9s2unPGBcD3Q/HOQyN3wfB3f9W4X2+iiZg2XbYoSC32xrOoxdH3r/FegxW4bu/" +
            "Byhs2vnWlyED3avMGhiN36HEwgx041O+kSm323DVYCJH3n3LmxhW4WnD/QyU5Su9yioD3TfUDCON33vKKBl04xXCyitH3jbTyCNW4WLJpSyN31zS" +
            "lSR04zHIlC1W4W3RPSWU5TXHmS5042jQ0DZ042zanjVW4TnbhTSN3/TbhDNH3qDcVjID3Wrd5jC322DeFy9s2pXfWC1g2cDgVStO2Bji6Cgx17fj" +
            "ByY01qTljSEN1aHoxxwp1NLrmxVg053wZw0H0xj2VfIH0xj2Iepg053w9OIp1NLr/h8p1NXxBRhg0yL15w4H0+j41PAH0+j4tudg0yL1vt8p1NXx" +
            "b9oN1aLvTCUN1aLvd9U01pPtRSo01pPtQ9Ix1z/seC0x1z/sks9O2CLrKTBO2CLrVs1g2TXqZTJg2TXqZMts2mfpVzRs2mfpYsm325HoWja325Ho" +
            "yccD3ejn8cJH3gXzVcQD3UvzB8a326LzisCN3yP/v8FH3iP/wcGN334LKsMD3SP/KMhs2g70XMWN318X8cJH3kIL5cS32yP/Ocpg2Xj0NsuN31Ii" +
            "esZH3ukWVcQD3fsKEcds2iP/mMxO2PD0FtON3+srN8xH3qYh8dNH3hAryccD3V4W8tQD3Q8qZc0D3dwgB8a326QKKta329YoYsm327QV1c632+cf" +
            "KMhs2jgKtNds2k0npNBs2rEeZMts2uAULMlg2SP/Mdlg2dAlOcpg2c8JZNJg2YYdVs1g2REUl8tO2CP/59pO2BokmMxO2FYJks9O2CQTZtRO2C4c" +
            "dc8x14L19twx1woigs4x1yP/2tI01i/2dc8x18QI09Yx15AaQ9Ix1wcSat801pcfIdgN1Tz3+NE01iP/2tI01hcItdk01qMYd9U01rQQOOMN1ckb" +
            "w90p1Fr4WtcN1SP/IdgN1QoHLt4N1aUVb9oN1aQOR+cp1LkXOuZg0wn6GN0p1CP/w90p1OwF9OIp1HQSvt8p1HIMYe1g06AR5u8H0/b7ueVg0yP/" +
            "OuZg0z0EIepg06kNtudg0yQJW/QH06YKl+8H0yP/5u8H01AC1PAH010FVfIH0y4IZw0H0y4IYAsH06YK1Q8H01AC1Q8H0/b7JRAH0yP/ghlg0wn6" +
            "Ahpg0yP/+CEp1Fr45w4H010Fghlg0z0EmicN1Tz3oyIp1CP/BRhg0yQJ4Sw01i/2YigN1SP/+CEp1OwFmxVg06kNRzAx14L1wy001iP/micN1QoH" +
            "/h8p1HIMIzNO2PD0OjEx1yP/4Sw01hcITCUN1aQOxxwp1HQSgjVg2Xj0JDRO2CP/RzAx18QIRSo01rQQkzds2g70kDZg2SP/IzNO2FYJjSEN1aUV" +
            "eC0x1wcSByY01qMYtTm326Lzqjhs2iP/gjVg2c8JKTBO2CQT6Cgx15Aa8jcD3ejnQjlH3l7nZjsD3Uvz1jq32yP/kzds2jgKZTJg2REUYDqN3+fm" +
            "yjxH3gXzkTwD3SP/tTm326QKmDtW4Wbm+j2N38jy/D1H3iP/7Dx049nlRT9W4YbyVzRs2uAUZjsD3fsKMj+N3yP/rkB04z7yWja327QVyjxH3kIL" +
            "g0BW4SP/8jcD3V4W+j2N334L80F04yP/QjlH3ukWRT9W4cALYDqN318XrkB04wcM7Dx0420YmDtW4eEX0DZ049ojnjVW4Q4jhTSN31IihDNH3qYh" +
            "VjID3dwg5jC32+cfFy9s2rEeWC1g2YYdVStO2C4cmS50494tlC1W4dospSyN3+sryitH3hAryioD3Q8qkSm329YoByhs2k0niiZg2dAl1SRO2Bok" +
            "xSIx1woiUiA01pcfgxwN1ckbdBgp1LkXWhJg06AR6QgH06wMZA5g0+AUGQYH0y0OLxMp1AwcYBYN1dMgCwMH0xoP3wlg00sX+ARg08cY3v9g00gZ" +
            "LA0p1EMfpgYp1D0h3v8p1OkhXRk01kwlXw8N1ZIkxQcN1eAm3v8N1aYnShsx1y0obhE01oop0gg01iYs6RxO2JoqwRIx174sfwkx14wvQR5g2Z0s" +
            "3xNO2G8vEApO2Gky3f9O2GozbB9s2l0uzBRg2asxiQpg2cg0oSC32ywwmhVs2p0z8gps2tg2lyED3Zsxbxa32581Xwu32/o4YCJH3soyGBcD3Tg3" +
            "tQsD3aw6DCON38szoxdH3oc4/AtH3hA83f9H3kE9yCNW4eM0GhiN36U5OQyN30A9lSR04xY2mxhW4d06egxW4Ys+3f9W4ck/KBl04zE8wgx04/Q/" +
            "3f904zlB2QAtTorJxQDAUe7KiQGJUfzKoQIfUubLnS0vSb38Vi3GR7r+6yXNPBTWyv/LUYjL3P4XUj3M2QAAVGvMBv+2Us3N4f/pUu7OwCS7Uv7k" +
            "TiHhU3rjlh0jVAnijhrDU/rghz75RFXxkzsWR8/v5jvqRvHuEyWOUh/koSG2U5vi6R33Uyvh2j7NRHbw6kAdQsjyPUHxQerxYkJxP9vztUJGP/3y" +
            "cEMsOxH0");
        var points=new Vector3[data.Length/6];
        for(int i=0;i<points.Length;i++){
            int k=i*6;
            points[i]=new Vector3((short)(data[k]|data[k+1]<<8),(short)(data[k+2]|data[k+3]<<8),
                (short)(data[k+4]|data[k+5]<<8))/16384f;
        }
        return points;
    }
    public bool TryBottom(Camera view,out Vector3 lowest){
        lowest=Vector3.zero;
        if(!view || !actor)return false;
        var state=actor.GetCurrentAnimatorStateInfo(0);
        if(!state.IsName("Base Layer.Sitting") && !state.IsName("Sitting"))return false;
        // The native seat uses the shared scene prop, outside the imported
        // avatar. Its mesh is visible even when the detector has no attachTarget.
        if(!target || !target.gameObject.activeInHierarchy){
            var pad=GameObject.Find("BarObject/Macaroon");if(!pad)return false;
            var filter=pad.GetComponent<MeshFilter>();
            if(!filter || !filter.sharedMesh || filter.sharedMesh.name!="macaron")return false;
            target=pad.transform;shell=pad.GetComponent<MeshRenderer>();
        }
        if(!shell || (!shell.enabled && !hidden))return false;
        var world=target.localToWorldMatrix;
        var clip=view.projectionMatrix*view.worldToCameraMatrix*world;
        float low=1e20f;
        foreach(var v in macaronHull){
            float w=clip.m30*v.x+clip.m31*v.y+clip.m32*v.z+clip.m33;
            if(w<=.00001f)continue;
            float y=(clip.m10*v.x+clip.m11*v.y+clip.m12*v.z+clip.m13)/w;
            if(y<low){low=y;lowest=world.MultiplyPoint3x4(v);}
        }
        return low<1e19f;
    }

    public void Follow(Vector3 shift,Transform skinHips){
        if(!target || !target.gameObject.activeInHierarchy || target.IsChildOf(skinHips) || shift.sqrMagnitude<1e-16f)return;
        moved=target;originalPosition=moved.localPosition;moved.position+=shift;correctedPosition=moved.localPosition;
    }
    public void Restore(){
        // A native update can reposition or reparent its prop between frames.
        // Only remove a local offset when it is still the one we applied.
        if(moved && (moved.localPosition-correctedPosition).sqrMagnitude<1e-10f)moved.localPosition=originalPosition;
        moved=null;
    }
}
