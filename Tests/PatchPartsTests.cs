using System;
using System.IO;
using System.Linq;

namespace GuguToolbox.PatchTests
{
    internal static partial class Program
    {
        private static PatchVariant[] SplitVariants()
        {
            var parts=PatchCatalog.Parse(ReadSource(Path.Combine("Patches","catalog.json")))
                .Where(p=>p.Parts!=null && (p.Edition=="Standard"||p.Edition=="Bilingual") &&
                    (p.Font=="Noto"||p.Font=="YunQ"));
            return parts.GroupBy(p=>p.Version).First(g=>g.Count()==4).ToArray();
        }

        private static void TestComponentPlans()
        {
            var all = SplitVariants();
            AssertEqual(5,all.SelectMany(p=>PatchParts.Required(p,null)).Select(a=>a.Sha256).Distinct().Count(),"deduped components");
            foreach(var target in all)
            {
                var other = all.Single(p=>p.Edition==target.Edition && p.Font!=target.Font);
                var only = PatchParts.Required(target,other).Single();
                AssertTrue(only == target.Parts.Typeface && only.Size < 7*1048576,"only small font for font change");
                var alternate = all.Single(p=>p.Edition!=target.Edition && p.Font==target.Font);
                AssertTrue(PatchParts.Required(target,alternate).Single()==target.Parts.Text,"only translations");
                AssertTrue(!PatchParts.Required(target,target).Any(),"nothing required");
            }
            var v=all.First();
            v.Parts.Layout=new[] {int.MinValue,3};
            RejectInvalid(v.Validate);
            v=all.Last();
            v.Parts.Typeface.File="../bad.zip";
            RejectInvalid(v.Validate);
        }

        private static void TestComponents(string source)
        {
            var all=SplitVariants();
            string game=Path.Combine(Path.GetTempPath(),"GuguFontTest-"+Guid.NewGuid().ToString("N"));
            string paks=Path.Combine(game,"ShooterGame","Content","Paks");
            Directory.CreateDirectory(paks);
            try
            {
                PatchVariant current=null;
                Func<PatchAsset,string> get=a=>Path.Combine(source,a.File);
                foreach(string key in new[]{"Bilingual-Noto","Bilingual-YunQ","Standard-YunQ","Standard-Noto","Bilingual-Noto"})
                {
                    var next=all.Single(p=>p.Edition+"-"+p.Font==key);
                    int calls=0;
                    Func<PatchAsset,string> fetch=a=>{
                        calls++;
                        if(current!=null)
                            AssertTrue(a==(next.Font==current.Font?next.Parts.Text:next.Parts.Typeface),"unexpected component");
                        return get(a);
                    };
                    // Lock unchanged files against replacement during each switch.
                    using(current==null ? null : File.OpenRead(Path.Combine(paks,Prefix+"ucas")))
                    using(current==null ? null : File.OpenRead(Path.Combine(paks,Prefix+"utoc")))
                        PatchLibrary.ChangeParts(game,current,next,fetch);
                    AssertEqual(current==null?3:1,calls,"only changed component requested");
                    AssertTrue(PatchLibrary.Inspect(game,all)==next,"match original "+key);
                    current=next;
                }
                var bad=all.Single(p=>p.Font=="YunQ" && p.Edition==current.Edition);
                string wrong=Path.Combine(game,"bad.zip");
                File.WriteAllBytes(wrong,new byte[]{1,2,3});
                RejectInvalid(()=>PatchLibrary.ChangeParts(game,current,bad,a=>wrong));
                bad.Hashes["pak"]=new string('0',64);
                RejectInvalid(()=>PatchLibrary.ChangeParts(game,current,bad,get));
                AssertTrue(PatchLibrary.Inspect(game,all)==current,"failed updates leave install intact");
                PatchLibrary.Change(game,current,null,null);
                AssertTrue(PatchLibrary.Inspect(game,all)==null,"uninstall");
            }
            finally { Directory.Delete(game,true); }
        }
    }
}
