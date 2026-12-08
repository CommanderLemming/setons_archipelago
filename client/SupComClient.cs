using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Text;
using System.Threading.Tasks;

namespace SupComClient
{
    internal static class SupComMaps
    {
        public static (MapData, List<string>, List<string>) Info(string Name)
        {
            Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream("SupComClient.c.png");

            List<string> names = new List<string>();
            List<byte[]> paks = new List<byte[]>();
            //byte[] test = new byte[source.Length];
            //source.Read(test);
            for (int i = 0; i < 6; i++)
            {
                byte[] readerArray4 = new byte[4];
                source.Read(readerArray4);
                int lengthOfData = BitConverter.ToInt32(readerArray4);
                byte[] DataA = new byte[lengthOfData];
                source.Read(DataA);
                paks.Add(DataA);
                names.Add(ReadStringFromStream(source));
            }
            MapData t1 = new MapData();
            List<string> t2 = new List<string>();
            List<string> t3 = new List<string>();
            for (int i = 0; i < 6; i++)
            {
                if (Name == names[i])
                {
                    source = new MemoryStream(paks[i]);
                    byte[] readerArray4 = new byte[4];
                    source.Read(readerArray4);
                    int lengthOfData = BitConverter.ToInt32(readerArray4);
                    byte[] DataA = new byte[lengthOfData];
                    source.Read(DataA);
                    for (int j = 0; j < lengthOfData; j++)
                    {
                        DataA[j]--;
                    }
                    t1 = JsonConvert.DeserializeObject<MapData>(Encoding.ASCII.GetString(DataA));

                    source.Read(readerArray4);
                    int amount = BitConverter.ToInt32(readerArray4);
                    for (int j = 0; j < amount; j++)
                    {
                        t2.Add(ReadStringFromStream(source));
                        source.Read(readerArray4);
                        int SizeOfData = BitConverter.ToInt32(readerArray4);
                        byte[] DataB = new byte[SizeOfData];
                        source.Read(DataB);
                        for (int f = 0; f < SizeOfData; f++)
                        {
                            DataB[f]--;
                        }
                        t3.Add(Encoding.ASCII.GetString(DataB));
                    }
                }
            }
            return (t1, t2, t3);
        }
        private static string ReadStringFromStream(Stream scmap)
        {
            byte[] readerArray1 = new byte[1];
            string ToReturn = "";
            while (true)
            {
                scmap.Read(readerArray1);
                if (readerArray1[0] == null || readerArray1[0] == 0)
                {
                    return ToReturn;
                }
                else
                {
                    ToReturn += Encoding.ASCII.GetString(readerArray1);
                }
            }
        }
        public static List<byte> crafting(MapData Map)
        {
            List<byte> scmap = new List<byte>();
            #region intro
            scmap.AddRange(Encoding.ASCII.GetBytes(Map.IntroText));
            scmap.AddRange(BitConverter.GetBytes(Map.MajorVersion));
            scmap.AddRange(Map.Unknown1);
            scmap.AddRange(Map.Unknown2);
            scmap.AddRange(BitConverter.GetBytes(Map.ScaledMapWidth));
            scmap.AddRange(BitConverter.GetBytes(Map.ScaledMapHeight));
            scmap.AddRange(Map.Unknown3);
            scmap.AddRange(Map.Unknown4);
            #endregion

            #region Preview Image
            scmap.AddRange(BitConverter.GetBytes(Map.PreviewImageDataLength));
            scmap.AddRange(Map.PreviewImageByteForm);
            #endregion

            #region HeightMap
            scmap.AddRange(BitConverter.GetBytes(Map.MinorVersion));
            scmap.AddRange(BitConverter.GetBytes(Map.MapWidth));
            scmap.AddRange(BitConverter.GetBytes(Map.MapHeight));
            scmap.AddRange(BitConverter.GetBytes(Map.HeightScale));
            scmap.AddRange(Map.HeightMapByteForm);
            if (Map.MinorVersion > 53)
            {
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.unknown7));
                scmap.Add(0);
            }
            scmap.AddRange(Encoding.ASCII.GetBytes(Map.Terrain));
            scmap.Add(0);
            scmap.AddRange(Encoding.ASCII.GetBytes(Map.texPathBackground));
            scmap.Add(0);
            scmap.AddRange(Encoding.ASCII.GetBytes(Map.texPathSkyCubemap));
            scmap.Add(0);
            if (Map.MinorVersion == 53)
            {
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.texPathEnvCubemap));
                scmap.Add(0);
            }
            if (Map.MinorVersion > 53)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.environmentLookupTexturesCount));
                for (int i = 0; i < Map.environmentLookupTexturesCount; i++)
                {
                    scmap.AddRange(Encoding.ASCII.GetBytes(Map.environmentLookupTexturesLabel[i]));
                    scmap.Add(0);
                    scmap.AddRange(Encoding.ASCII.GetBytes(Map.environmentLookupTexturesFile[i]));
                    scmap.Add(0);
                }
            }
            #endregion

            #region RenderSettings
            scmap.AddRange(BitConverter.GetBytes(Map.lightingMultiplier));

            scmap.AddRange(BitConverter.GetBytes(Map.lightDirectionX));
            scmap.AddRange(BitConverter.GetBytes(Map.lightDirectionY));
            scmap.AddRange(BitConverter.GetBytes(Map.lightDirectionZ));

            scmap.AddRange(BitConverter.GetBytes(Map.ambienceLightColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.ambienceLightColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.ambienceLightColorB));

            scmap.AddRange(BitConverter.GetBytes(Map.lightColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.lightColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.lightColorB));

            scmap.AddRange(BitConverter.GetBytes(Map.shadowFillColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.shadowFillColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.shadowFillColorB));

            scmap.AddRange(BitConverter.GetBytes(Map.specularColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.specularColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.specularColorB));
            scmap.AddRange(BitConverter.GetBytes(Map.specularColorA));

            scmap.AddRange(BitConverter.GetBytes(Map.bloom));

            scmap.AddRange(BitConverter.GetBytes(Map.fogColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.fogColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.fogColorB));

            scmap.AddRange(BitConverter.GetBytes(Map.fogStart));
            scmap.AddRange(BitConverter.GetBytes(Map.fogEnd));

            scmap.AddRange(BitConverter.GetBytes(Map.hasWater));

            scmap.AddRange(BitConverter.GetBytes(Map.waterElevation));
            scmap.AddRange(BitConverter.GetBytes(Map.waterElevationDeep));
            scmap.AddRange(BitConverter.GetBytes(Map.waterElevationAbyss));

            scmap.AddRange(BitConverter.GetBytes(Map.surfaceColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.surfaceColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.surfaceColorB));

            scmap.AddRange(BitConverter.GetBytes(Map.colorLerpMin));
            scmap.AddRange(BitConverter.GetBytes(Map.colorLerpMax));

            scmap.AddRange(BitConverter.GetBytes(Map.refraction));

            scmap.AddRange(BitConverter.GetBytes(Map.fresnelBias));
            scmap.AddRange(BitConverter.GetBytes(Map.fresnelPower));

            scmap.AddRange(BitConverter.GetBytes(Map.reflectionUnit));
            scmap.AddRange(BitConverter.GetBytes(Map.reflectionSky));

            scmap.AddRange(BitConverter.GetBytes(Map.sunShininess));
            scmap.AddRange(BitConverter.GetBytes(Map.sunStrength));
            scmap.AddRange(BitConverter.GetBytes(Map.sunGlow));

            scmap.AddRange(BitConverter.GetBytes(Map.unknown8));
            scmap.AddRange(BitConverter.GetBytes(Map.unknown9));

            scmap.AddRange(BitConverter.GetBytes(Map.sunColorR));
            scmap.AddRange(BitConverter.GetBytes(Map.sunColorG));
            scmap.AddRange(BitConverter.GetBytes(Map.sunColorB));

            scmap.AddRange(BitConverter.GetBytes(Map.reflectionSun));
            scmap.AddRange(BitConverter.GetBytes(Map.unknown10));
            #endregion

            #region Texture Maps
            scmap.AddRange(Encoding.ASCII.GetBytes(Map.texPathWaterCubemap));
            scmap.Add(0);
            scmap.AddRange(Encoding.ASCII.GetBytes(Map.texPathWaterRamp));
            scmap.Add(0);
            for (int i = 0; i < 4; i++)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.normalsFrequency[i]));
            }
            for (int i = 0; i < 4; i++)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.waveTextureScaleX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.waveTextureScaleY[i]));
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.waveTexturePath[i]));
                scmap.Add(0);
            }

            #region waves
            scmap.AddRange(BitConverter.GetBytes(Map.waveGeneratorCount));
            for (int i = 0; i < Map.waveGeneratorCount; i++)
            {
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.textureName[i]));
                scmap.Add(0);
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.rampName[i]));
                scmap.Add(0);

                scmap.AddRange(BitConverter.GetBytes(Map.positionX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.positionY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.positionZ[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.rotation[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.velocityX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.velocityY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.velocityZ[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.lifetimeFirst[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.lifetimeSecond[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.periodFirst[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.periodSecond[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.scaleFirst[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.scaleSecond[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.frameCount[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.frameRateFirst[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.frameRateSecond[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.stripCount[i]));
            }
            #endregion

            if (Map.MinorVersion > 53)
            {
                scmap.AddRange(Map.unkownData12);
            }
            else
            {
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.noTileset));
                scmap.Add(0);
            }

            #region strata
            if (Map.MinorVersion > 53)
            {
                for (int i = 0; i < 10; i++)
                {
                    scmap.AddRange(Encoding.ASCII.GetBytes(Map.albedoFile[i]));
                    scmap.Add(0);
                    scmap.AddRange(BitConverter.GetBytes(Map.albedoScale[i]));
                }
                for (int i = 0; i < 10; i++)
                {
                    if (i != 9)
                    {
                        scmap.AddRange(Encoding.ASCII.GetBytes(Map.normalFile[i]));
                        scmap.Add(0);
                        scmap.AddRange(BitConverter.GetBytes(Map.normalScale[i]));
                    }
                }
            }
            else
            {
                scmap.AddRange(BitConverter.GetBytes(Map.strataCount));
                for (int i = 0; i < Map.strataCount; i++)
                {
                    scmap.AddRange(Encoding.ASCII.GetBytes(Map.albedoFile[i]));
                    scmap.Add(0);
                    scmap.AddRange(Encoding.ASCII.GetBytes(Map.normalFile[i]));
                    scmap.Add(0);
                    scmap.AddRange(BitConverter.GetBytes(Map.albedoScale[i]));
                    scmap.AddRange(BitConverter.GetBytes(Map.normalScale[i]));
                }
            }
            #endregion


            scmap.AddRange(BitConverter.GetBytes(Map.unknown13));
            scmap.AddRange(BitConverter.GetBytes(Map.unknown14));

            #region decals
            scmap.AddRange(BitConverter.GetBytes(Map.decalsCount));
            for (int i = 0; i < Map.decalsCount; i++)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.decalId[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.unknown15[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.unknown16[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.decalsTexturePathLength[i]));
                scmap.AddRange(Map.decalsTexturePath[i]);
                scmap.AddRange(BitConverter.GetBytes(Map.decalsTexturePathLength2[i]));
                scmap.AddRange(Map.decalsTexturePath2[i]);

                scmap.AddRange(BitConverter.GetBytes(Map.Decal_scaleX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.Decal_scaleY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.Decal_scaleZ[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.Decal_positionX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.Decal_positionY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.Decal_positionZ[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.Decal_rotationX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.Decal_rotationY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.Decal_rotationZ[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.cutOffLOD[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.ownerArmy[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.unknown17[i]));
            }
            #endregion

            #region decal grups
            scmap.AddRange(BitConverter.GetBytes(Map.decalGroupsCount));
            for (int i = 0; i < Map.decalGroupsCount; i++)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.decalGroupId[i]));
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.decalGroupName[i]));
                scmap.Add(0);

                scmap.AddRange(BitConverter.GetBytes(Map.decalGroupEntriesCount[i]));
                for (int j = 0; j < Map.decalGroupEntriesCount[i]; j++)
                {
                    scmap.AddRange(BitConverter.GetBytes(Map.decalGroupEntry[i][j]));
                }
            }
            #endregion

            #region NormalMaps
            scmap.AddRange(BitConverter.GetBytes(Map.NormalMapsWidth));
            scmap.AddRange(BitConverter.GetBytes(Map.NormalMapsHeight));

            scmap.AddRange(BitConverter.GetBytes(Map.normalMapsCount));
            for (int i = 0; i < Map.normalMapsCount; i++)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.normalMapDataLength[i]));
                scmap.AddRange(Map.normalMapData[i]);
            }
            #endregion

            if (Map.MinorVersion == 53)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.unknown20));
            }

            scmap.AddRange(BitConverter.GetBytes(Map.textureMapDataLength));
            scmap.AddRange(Map.textureMapData);

            if (Map.MinorVersion == 53)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.unknown21));
            }

            scmap.AddRange(BitConverter.GetBytes(Map.waterMapDataLength));
            scmap.AddRange(Map.waterMapData);

            if (Map.MinorVersion > 53)
            {
                scmap.AddRange(BitConverter.GetBytes(Map.unknown22));
                scmap.AddRange(BitConverter.GetBytes(Map.unknown23MapDataLength));
                scmap.AddRange(Map.unknown23MapData);
            }

            scmap.AddRange(Map.waterFoamMapData);
            scmap.AddRange(Map.waterFlatnessMapData);
            scmap.AddRange(Map.waterDepthBiasMapData);
            scmap.AddRange(Map.terrainTypeData);

            if (Map.MinorVersion > 53)
            {
                scmap.AddRange(Map.unknown25);
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.unknown26));
                scmap.Add(0);
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.unknown27));
                scmap.Add(0);
                scmap.AddRange(BitConverter.GetBytes(Map.unknown28));
                scmap.AddRange(Map.unknown29);
                scmap.AddRange(Map.unknown30);
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.unknown31));
                scmap.Add(0);
                scmap.AddRange(Map.unknown32);
            }
            #endregion

            #region props
            scmap.AddRange(BitConverter.GetBytes(Map.propsCount));
            for (int i = 0; i < Map.propsCount; i++)
            {
                scmap.AddRange(Encoding.ASCII.GetBytes(Map.blueprintPath[i]));
                scmap.Add(0);

                scmap.AddRange(BitConverter.GetBytes(Map.prop_positionX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_positionY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_positionZ[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationX1[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationX2[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationX3[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationY1[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationY2[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationY3[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationZ1[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationZ2[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_rotationZ3[i]));

                scmap.AddRange(BitConverter.GetBytes(Map.prop_scaleX[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_scaleY[i]));
                scmap.AddRange(BitConverter.GetBytes(Map.prop_scaleZ[i]));
            }
            #endregion
            return scmap;
        }
    }
}
