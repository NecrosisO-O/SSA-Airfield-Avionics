using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using KerbalKonstructs.Core;
using UnityEngine;

namespace SSAAirfield
{
    // KK 1.12.2 imports every height map as Greyscale, losing the PNG's alpha.
    // Restore HeightAlpha only on this airport's named map before gameplay.
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class AirfieldTerrain : MonoBehaviour
    {
        IEnumerator Start()
        {
            string path=Path.Combine(KSPUtil.ApplicationRootPath,"GameData/SSAAirfield/Terrain/KSC_Terrain.png");
            if(!File.Exists(path))yield break;
            for(int attempt=0;attempt<100;attempt++)
            {
                var instance=DecalsDatabase.GetAllMapDecalInstances().FirstOrDefault(d=>d.Name=="SSAA_KSC_Terrain");
                if(instance!=null)
                {
                    var field=typeof(MapDecalInstance).GetField("mapDecal",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
                    if(field==null)throw new MissingFieldException("Kerbal Konstructs MapDecalInstance.mapDecal");
                    var decal=field.GetValue(instance) as PQSMod_MapDecal;
                    if(decal!=null && decal.heightMap!=null)
                    {
                        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
                        if(!texture.LoadImage(File.ReadAllBytes(path)))throw new InvalidDataException("Cannot load SSAAirfield terrain height/alpha map.");
                        decal.heightMap.CreateMap(MapSO.MapDepth.HeightAlpha,texture);
                        Destroy(texture);
                        decal.OnSetup();decal.sphere.RebuildSphere();
                        Debug.Log("[SSAAirfield] Terrain height/alpha restored for SSAA_KSC_Terrain; other maps unchanged.");
                        yield break;
                    }
                }
                yield return new WaitForSecondsRealtime(0.1f);
            }
            Debug.LogError("[SSAAirfield] Named terrain decal was not initialized by KK.");
        }
    }
}
