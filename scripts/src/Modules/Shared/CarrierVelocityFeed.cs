// A saved velocity is a configuration hint only. Two advancing publications bind a live source.
class CarrierVelocityFeed
{
    public const string Required = "; EMM-A Flip & Burn velocity required\n";
    const string prefix = "; EMM-A velocity 1|";
    string previous;
    long publisher, epoch, sequence, sourceStamp, received, gridId, remoteId, pilotId;
    bool required, usable, bound;
    public bool Virtual;
    public bool Native { get { return usable && bound && !required; } }
    public VRageMath.Vector3D Velocity;

    public bool Read(string raw, long grid, long remote, long pilot, long now, System.Func<long,bool> access, bool mustUseVirtual = false)
    {
        raw = raw ?? "";
        if (grid != gridId || remote != remoteId || pilot != pilotId)
        {
            previous = null; bound = usable = Virtual = false; publisher = epoch = sequence = 0;
            gridId = grid; remoteId = remote; pilotId = pilot;
        }
        if (previous != raw)
        {
            previous = raw;
            usable = Virtual = false;
            if (!raw.StartsWith(prefix, System.StringComparison.Ordinal))
            {
                if (raw.StartsWith("; EMM-A velocity ", System.StringComparison.Ordinal) || raw.IndexOf("\n; EMM-A velocity ", System.StringComparison.Ordinal) >= 0) required = true;
            }
            else
            {
                required = true;
                int end = raw.IndexOf('\n');
                if (end < 0) end = raw.Length;
                if (end >= prefix.Length && end <= 260)
                {
                    string[] f = raw.Substring(prefix.Length, end-prefix.Length).TrimEnd('\r').Split('|');
                    long g,r,p,id,e,q,t;
                    if (f.Length >= 8 && long.TryParse(f[0],out g) && g==grid && long.TryParse(f[1],out r) && r==remote
                        && long.TryParse(f[2],out p) && p==pilot && long.TryParse(f[3],out id) && id>0 && access(id)
                        && long.TryParse(f[4],out e) && e>0 && long.TryParse(f[5],out q) && q>0 && long.TryParse(f[6],out t)
                        && t >= now-10000000L && t <= now+20000000L && (id!=publisher || e>=epoch))
                    {
                        bool same = id==publisher && e==epoch;
                        if (!same || q>sequence && t>=sourceStamp)
                        {
                            publisher=id;epoch=e;sequence=q;sourceStamp=t;received=now;
                            bound=same;
                            if (bound && f.Length==8 && f[7]=="N") { required=false;usable=true; }
                            if (bound && f.Length==11 && f[7]=="V")
                            {
                                double x,y,z;
                                var style=System.Globalization.NumberStyles.Float;
                                var culture=System.Globalization.CultureInfo.InvariantCulture;
                                if (double.TryParse(f[8],style,culture,out x) && double.TryParse(f[9],style,culture,out y)
                                    && double.TryParse(f[10],style,culture,out z))
                                {
                                    Velocity=new VRageMath.Vector3D(x,y,z);
                                    Virtual=usable=Velocity.IsValid();
                                }
                            }
                        }
                    }
                }
            }
        }
        if (mustUseVirtual) required = true;
        return !required || usable && bound && (!mustUseVirtual || Virtual) && now>=received && now-received<=10000000L && sourceStamp>=now-10000000L;
    }
}
