///<Behnam>
using System;
using System.Xml.Serialization;
using Mosaic.Simulation;
using SoilLayering = Mosaic.Simulation.SoilLayering;



namespace Mosaic.Project
{
    [Serializable]
    public class SoilLayer : Child<double>
    {
        //TR - 08/23
        private double kqlUser;
        private double kqlEst;
        private double ssatUser;
        private double ssatEst; 
        private double sdulUser;
        private double sdulEst; 
        private double sllUser;
        private double sllEst; 
        private double depth;
        private double norgLayer;
        private double ko;

        public double growth;  /* Growth oefficient between 0 et 1 */
        public double ramif;  /* Mutiplying coefficient for the distance inter-ramif  */
        public double iCMeca;  /* Intensity of the mechanical stress */
        public double oCMeca;   /* Orientation of the mechanical stress (O iso, ou 1 vert) */

        //TR - 06/24
        private double clayUser;
        private double clayEst;
        private double siltUser;
        private double siltEst;
        private double sandUser;
        private double sandEst;
        private double cOrg;
        private double gravel;
        private double koUser;
        private double koEst;

        public double Growth
        {
            get { return growth; }
            set { this.SetStruct(ref growth, ref value, "Growth"); }
        }


        public double Ramif
        {
            get { return ramif; }
            set { this.SetStruct(ref ramif, ref value, "Ramif"); }
        }

        public double ICMeca
        {
            get { return iCMeca; }
            set { this.SetStruct(ref iCMeca, ref value, "ICMeca"); }
        }

        public double OCMeca
        {
            get { return oCMeca; }
            set { this.SetStruct(ref oCMeca, ref value, "OCMeca"); }
        }


        //TR - 01/23
        private double bdUser=1.4;
        private double bdEst=1.4;
        private string texture;
        private double residualUser;
        private double residualEst;
        private double saturatedUser;
        private double saturatedEst;
        private double alphaUser;
        private double alphaEst;
        private double nUser;
        private double nEst;
        private double airEntryUser;
        private double airEntryEst;
        private double bUser;
        private double bEst;
        private double bd0=1.4;

        #region Clay
        ///<summary>
        ///The Layer clay.
        ///</summary>
        public double Clay
        {
            get
            {
                if (SoilItemParent != null && SoilItemParent.HydraulicStrategy == "Class PTFs") return Math.Round(clayEst, 2);
                return Math.Round(clayUser, 2);
            }
            set
            {
                if (SoilItemParent != null && SoilItemParent.HydraulicStrategy == "Class PTFs") this.SetStruct(ref clayEst, ref value, "ClayEst");
                else this.SetStruct(ref clayUser, ref value, "ClayUser");
                AssertClay();
                AssertSoilTexture();
            }
        }

        public double ClayUser
        {
            get { return clayUser; }
            set 
            { 
                this.SetStruct(ref clayUser, ref value, "ClayUser");
            }
        }

        public double ClayEst
        {
            get { return clayEst; }
            set { this.SetStruct(ref clayEst, ref value, "ClayEst"); }
        }

        private void AssertClay()
        {
            this.Assert(Clay, d => d >= 0 && d <= 100, "Clay content", ">=0 and <=100", null);
        }
        #endregion

        #region Silt
        ///<summary>
        ///The Layer Silt.
        ///</summary>
        public double Silt
        {
            get
            {
                if (SoilItemParent != null && SoilItemParent.HydraulicStrategy == "Class PTFs") return Math.Round(siltEst, 2);
                return Math.Round(siltUser, 2);
            }
            set
            {
                if (SoilItemParent != null && SoilItemParent.HydraulicStrategy == "Class PTFs") this.SetStruct(ref siltEst, ref value, "SiltEst");
                else this.SetStruct(ref siltUser, ref value, "SiltUser");
                AssertSilt();
                AssertSoilTexture();
            }
        }

        public double SiltUser
        {
            get { return siltUser; }
            set 
            { 
                this.SetStruct(ref siltUser, ref value, "SiltUser");
            }
        }

        public double SiltEst
        {
            get { return siltEst; }
            set { this.SetStruct(ref siltEst, ref value, "SiltEst"); }
        }

        private void AssertSilt()
        {
            this.Assert(Silt, d => d >= 0 && d <= 100, "Silt content", ">=0 and <=100", null);
        }
        #endregion

        #region Sand
        ///<summary>
        ///The Layer Sand.
        ///</summary>
        public double Sand
        {
            get
            {
                if (SoilItemParent != null && SoilItemParent.HydraulicStrategy == "Class PTFs") return Math.Round(sandEst, 2);
                return Math.Round(sandUser, 2);
            }
            set
            {
                if (SoilItemParent != null && SoilItemParent.HydraulicStrategy == "Class PTFs") this.SetStruct(ref sandEst, ref value, "SandEst");
                else this.SetStruct(ref sandUser, ref value, "SandUser");
                AssertSand();
                AssertSoilTexture();
            }
        }

        public double SandUser
        {
            get { return sandUser; }
            set 
            { 
                this.SetStruct(ref sandUser, ref value, "SandUser");
            }
        }

        public double SandEst
        {
            get { return sandEst; }
            set { this.SetStruct(ref sandEst, ref value, "SandEst"); }
        }


        private void AssertSand()
        {
            this.Assert(Sand, d => d >= 0 && d <= 100, "Sand content", ">=0 and <=100", null);
        }
        #endregion

        private void AssertSoilTexture()
        {
            this.Assert(Clay, d => (d + Silt + Sand) == 100, "Clay, sand and silt content", "==100", null);
        }

        #region Kql
        ///<summary>
        ///The Layer Kq.
        ///</summary>
        public double Kql
        {
            get
            {
                if (SoilItemParent!=null && SoilItemParent.IsKqCalcStatic) return KqlEst;
                else return kqlUser;
            }
            set
            {
                if (SoilItemParent != null && SoilItemParent.IsKqCalcStatic) this.SetStruct(ref kqlEst, ref value, "KqlEst");
                else this.SetStruct(ref kqlUser, ref value, "KqlUser");
            }
        }

        public double KqlUser
        {
            get { return kqlUser; }
            set { this.SetStruct(ref kqlUser, ref value, "KqlUser"); }
        }

        public double KqlEst
        {
            get
            {
                if (SoilItemParent != null && SoilItemParent.IsKqCalcStatic)
                {
                    if (Clay <= 9.5) kqlEst = 1;
                    if (Clay <= 58.3 & Clay > 9.5) kqlEst = Math.Round(1.0271 - 0.000302 * (Clay * Clay), 2);
                    if (Clay > 58.3) kqlEst = 0;
                }
                return kqlEst;
            }
            set
            {
                this.SetStruct(ref kqlEst, ref value, "KqlEst");
            }
        }
        #endregion

        #region SSAT
        ///<summary>
        ///The Layer SSAT.
        ///</summary>
        public double SSAT
        {
            get
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Moisture" || 
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs")) 
                    return Math.Round(ssatEst, 2);
                return Math.Round(ssatUser, 2);
            }
            set
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Moisture" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    this.SetStruct(ref ssatEst, ref value, "SSATEst");
                else this.SetStruct(ref ssatUser, ref value, "SSATUser");
                NotifyPropertyChanged("AWC");
                AssertSSAT();
                AssertSDUL();
                AssertSLL();
            }
        }

        public double SSATUser
        {
            get { return ssatUser; }
            set { this.SetStruct(ref ssatUser, ref value, "SSATUser"); }
        }
        
        public double SSATEst
        {
            get { return ssatEst; }
            set { this.SetStruct(ref ssatEst, ref value, "SSATEst"); }
        }

        private void AssertSSAT()
        {
            this.Assert(ssatUser, d => d >= 0 && d < 100 && d >= sdulUser, "Saturation", ">=0 and <=100 and >=Field capacity", null);
        }
        #endregion

        #region SDUL
        ///<summary>
        ///The Layer SDUL.
        ///</summary>
        public double SDUL
        {
            get 
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Moisture" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    return Math.Round(sdulEst,2);
                return Math.Round(sdulUser,2); 
            }
            set
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Moisture" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    this.SetStruct(ref sdulEst, ref value, "SDULEst");
                else this.SetStruct(ref sdulUser, ref value, "SDULUser");
                NotifyPropertyChanged("AWC");
                AssertSSAT();
                AssertSDUL();
                AssertSLL();
            }
        }

        public double SDULUser
        {
            get { return sdulUser; }
            set { this.SetStruct(ref sdulUser, ref value, "SDULUser"); }
        }

        public double SDULEst
        {
            get { return sdulEst; }
            set { this.SetStruct(ref sdulEst, ref value, "SDULEst"); }
        }

        private void AssertSDUL()
        {
            this.Assert(sdulUser, d => d >= 0 && d <= 100 && d <= ssatUser && d >= sllUser, "Field capacity", ">=0 and <=100 and <=Saturation and >=Perment wilting point", null);
        }
        #endregion

        #region SLL
        ///<summary>
        ///The Layer SLL.
        ///</summary>
        public double SLL
        {
            get
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Moisture" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    return Math.Round(sllEst, 2);
                return Math.Round(sllUser, 2);
            }
            set
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Moisture" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    this.SetStruct(ref sllEst, ref value, "SLLEst");
                else this.SetStruct(ref sllUser, ref value, "SLLUser");
                NotifyPropertyChanged("AWC");
                AssertSSAT();
                AssertSDUL();
                AssertSLL();
            }
        }

        public double SLLUser
        {
            get { return sllUser; }
            set { this.SetStruct(ref sllUser, ref value, "SLLUser"); }
        }

        public double SLLEst
        {
            get { return sllEst; }
            set { this.SetStruct(ref sllEst, ref value, "SLLEst"); }
        }

        private void AssertSLL()
        {
            this.Assert(sllUser, d => d >= 0 && d <= 100 && d <= ssatUser && d <= sdulUser, "Permanent wilting point", ">=0 and <=100 and <=Saturation and <=Field capacity", null);
        }
        #endregion
        
        public double COrg
        {
            get {  return cOrg;

            }
            set
            {
                this.SetStruct(ref cOrg, ref value, "COrg");
            }
        }

        public double Gravel
        {
            get
            {
                return gravel;

            }
            set
            {
                this.SetStruct(ref gravel, ref value, "Gravel");
            }
        }
        

        ///<summary>
        ///The Layer depth.
        ///</summary>
        public double Depth
        {
            get { return depth; }
            set 
            {
                if (this.SetStruct(ref depth, ref value, "Depth")) NotifyPropertyChanged("AWC");
                this.Assert(depth, d => d > 0 && d < 10, "Depth", ">0 and <10", null);
            }
        }

        ///<summary>
        ///The Layer Norg.
        ///</summary>
        public double NorgLayer
        {
            get
            {
                
                //if (Depth < SoilItem.MaxMineralizationDepthStatic)
                //{
                   if(SoilItemParent != null && SoilItemParent != null) norgLayer = SoilItemParent.NoStatic/(SoilItemParent.MaxMineralizationDepthStatic/SoilLayering.Thickness);
                //}
                else { norgLayer = 0.0; }
                return norgLayer;
            }
            set
            {
                this.SetStruct(ref norgLayer, ref value, "NorgLayer");
                AssertNorgLayer();
            }
        }

        private void AssertNorgLayer()
        {
        }

        ///<summary>
        ///The Layer Ko.
        ///</summary>


        public double Ko
        {
            get
            {
                if (SoilItemParent != null && SoilItemParent.CalcKoRate == true) return Math.Round(SoilItemParent.Kopot * SoilItemParent.ActOrgN * Math.Exp(-SoilItemParent.ClayContResp * Clay * 10 / 1000) *
                   Math.Exp(-SoilItemParent.PHResp * (SoilItemParent.PH - SoilItemParent.OptpH) * (SoilItemParent.PH - SoilItemParent.OptpH)) *
                   (SoilItemParent.CNSlope * Math.Exp(-SoilItemParent.CNratioRespCoeff * (SoilItemParent.CtoN - SoilItemParent.OptCNratio) *
                   (SoilItemParent.CtoN - SoilItemParent.OptCNratio)) + SoilItemParent.CNintercept) * 1 / (1 + (SoilItemParent.CaCO3resp * SoilItemParent.Caco3 / 1000)), 5);
                else return Math.Round(koUser, 5);
            }
            set
            {
                if (SoilItemParent != null && SoilItemParent.CalcKoRate == true) this.SetStruct(ref koEst, ref value, "KoEst");
                else this.SetStruct(ref koUser, ref value, "koUser");

            }
        }

        public double KoUser
        {
            get
            {
                return koUser;
            }
            set
            {
                this.SetStruct(ref koUser, ref value, "KoUser");
                AssertKo();
            }
        }

        public double KoEst
        {
            get
            {
                return koEst;
            }
            set
            {
                this.SetStruct(ref koEst, ref value, "KoEst");
                AssertKo();
            }
        }

      


        private void AssertKo()
        {
        }


        //TR - 01/23
        ///<summary>
        ///The Layer Bd.
        ///</summary>
        public double Bd
        {
            get 
            {
                if (SoilItemParent != null && ((SoilItemParent.HydraulicStrategy == "Class PTFs" && texture != null && checkBdTexture(bdUser, true)) ||
                    (SoilItemParent.HydraulicStrategy == "Continuous PTFs" && checkBdTexture(bdUser, false)) || 
                    (SoilItemParent.HydraulicStrategy == "Manually"))) return BdUser;
                else return BdEst; 
            }
            set
            {
                if (SoilItemParent != null && ((SoilItemParent.HydraulicStrategy == "Class PTFs" && texture != null && checkBdTexture(bdUser, true)) ||
                    (SoilItemParent.HydraulicStrategy == "Continuous PTFs" && checkBdTexture(bdUser, false)) ||
                    (SoilItemParent.HydraulicStrategy == "Manually"))) this.SetStruct(ref bdUser, ref value, "BdUser");
                else this.SetStruct(ref bdEst, ref value, "BdEst");
            }
        }
        
        public double BdUser
        {
            get { if(bdUser > 0) return bdUser;
                   else return Bd0; }
            set
            {
                this.SetStruct(ref bdUser, ref value, "BdUser");
                if (bdUser<=0) { this.SetStruct(ref bdUser, ref value, "Bd0"); }
            }
        }

        public double Bd0
        {
            get { if (bd0 > 0) return bd0;
                else return 1.4;
            }
            set
            {

               this.SetStruct(ref bd0, ref value, "Bd0");
            }
        }



        public double BdEst
        {
            get
            {
                if (bdEst > 0) return bdEst;
                else return bd0;
            }
            set
            {
                this.SetStruct(ref bdEst, ref value, "BdEst");
                if (BdEst <= 0) { this.SetStruct(ref bdUser, ref value, "Bd0"); }
            }
        }
        
        ///<summary>
        ///The Layer texture.
        ///</summary>
        public string Texture
        {
            get { return texture; }
            set
            {
                this.SetObject(ref texture, ref value, "Texture");
            }
        }

        #region Residual
        ///<summary>
        ///The Layer residual.
        ///</summary>
        public double Residual
        {
            get
            {
                return Math.Round(residualUser, 5);
            }
            set
            {
                this.SetStruct(ref residualUser, ref value, "ResidualUser");
            }
        }

        public double ResidualUser
        {
            get { return residualUser; }
            set { this.SetStruct(ref residualUser, ref value, "ResidualUser"); }
        }
        
        public double ResidualEst
        {
            get { return residualEst; }
            set { this.SetStruct(ref residualEst, ref value, "ResidualEst"); }
        }
        #endregion

        #region Saturated
        ///<summary>
        ///The Layer saturated.
        ///</summary>
        public double Saturated
        {
            get
            {
                return Math.Round(saturatedUser, 5);
            }
            set
            {
                this.SetStruct(ref saturatedUser, ref value, "SaturatedUser");
            }
        }

        public double SaturatedUser
        {
            get { return saturatedUser; }
            set { this.SetStruct(ref saturatedUser, ref value, "SaturatedUser"); }
        }

        public double SaturatedEst
        {
            get { return saturatedEst; }
            set { this.SetStruct(ref saturatedEst, ref value, "SaturatedEst"); }
        }
        #endregion

        #region Alpha
        ///<summary>
        ///The Layer alpha.
        ///</summary>
        public double Alpha
        {
            get
            {
                return Math.Round(alphaUser, 5);
            }
            set
            {
                this.SetStruct(ref alphaUser, ref value, "AlphaUser");
            }
        }

        public double AlphaUser
        {
            get { return alphaUser; }
            set { this.SetStruct(ref alphaUser, ref value, "AlphaUser"); }
        }

        public double AlphaEst
        {
            get { return alphaEst; }
            set { this.SetStruct(ref alphaEst, ref value, "AlphaEst"); }
        }
        #endregion

        #region N
        ///<summary>
        ///The Layer n.
        ///</summary>
        public double N
        {
            get
            {
                return Math.Round(nUser, 5);
            }
            set
            {
                this.SetStruct(ref nUser, ref value, "NUser");
            }
        }

        public double NUser
        {
            get { return nUser; }
            set { this.SetStruct(ref nUser, ref value, "NUser"); }
        }

        public double NEst
        {
            get { return nEst; }
            set { this.SetStruct(ref nEst, ref value, "NEst"); }
        }
        #endregion

        #region AirEntry
        ///<summary>
        ///The Layer AirEntry.
        ///</summary>
        public double AirEntry
        {
            get
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Swrc" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs")) 
                    return Math.Round(airEntryEst, 5);
                else return Math.Round(airEntryUser, 5);
            }
            set
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Swrc" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    this.SetStruct(ref airEntryEst, ref value, "AirEntryEst");
                else this.SetStruct(ref airEntryUser, ref value, "AirEntryUser");
            }
        }

        public double AirEntryUser
        {
            get { return airEntryUser; }
            set { this.SetStruct(ref airEntryUser, ref value, "AirEntryUser"); }
        }

        public double AirEntryEst
        {
            get { return airEntryEst; }
            set { this.SetStruct(ref airEntryEst, ref value, "AirEntryEst"); }
        }
        #endregion

        #region B
        ///<summary>
        ///The Layer b.
        ///</summary>
        public double B
        {
            get
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Swrc" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    return Math.Round(bEst, 5);
                else return Math.Round(bUser, 5);
            }
            set
            {
                if (SoilItemParent != null && (SoilItemParent.HydraulicStrategy == "Class PTFs" || SoilItemParent.HydraulicStrategy == "Swrc" ||
                    SoilItemParent.HydraulicStrategy == "Continuous PTFs"))
                    this.SetStruct(ref bEst, ref value, "BEst");
                else this.SetStruct(ref bUser, ref value, "BUser");
            }
        }

        public double BUser
        {
            get { return bUser; }
            set { this.SetStruct(ref bUser, ref value, "BUser"); }
        }

        public double BEst
        {
            get { return bEst; }
            set { this.SetStruct(ref bEst, ref value, "BEst"); }
        }
        #endregion

        [XmlIgnore]
        public double AWC
        {
            get
            {
                var soilItem = SoilItemParent;
                double res = 0;

                if (soilItem != null)
                {
                    var depthMM = Depth * 1000;
                    var thisIndex = soilItem.Layers.IndexOf(this);
                    if (thisIndex > 0)
                        res = (depthMM - (soilItem.Layers[thisIndex - 1].Depth * 1000)) * (SDUL - SLL) / 100.0;
                    else
                        res = depthMM * (SDUL - SLL) / 100.0;

                    res = Math.Round(res * 10) / 10; // Rounded to one decimal place
                }
                return res;
            }
        }

        public SoilLayer()
        {
            Bd0 = 1.4;
            BdEst = 1.4;
            Clay = 30;
            Silt = 50;
            Sand = 20;
            Kql = Math.Round(1.0271 - 0.000302 * (900), 2);
            SSAT = 56;
            SDUL = 36;
            SLL = 16;
            Depth = 1;
            NorgLayer = 100;
            Ko = 0.0003;
            Texture = "Medium";
            Bd = 1.4;
            BdUser = 1.4;
            KoUser = 4E-5;
            COrg = 2.5;
            Gravel = 17;
            Growth = 1.75;
            Ramif = 1;
            ICMeca = 0.02;
            OCMeca = 0.0;

        }

        public SoilLayer(double clay, double kql, double ssat, double sdul, double sll, double no, double ko)
        {
            Clay = clay;
            Kql = kql;
            SSAT = ssat;
            SDUL = sdul;
            SLL = sll;
            NorgLayer = no;
            Ko = ko;

        }


        public SoilLayer(double growth, double ramif, double iCMeca, double oCMeca)
        {
            Growth = growth;
            Ramif = ramif;
            ICMeca = iCMeca;
            OCMeca = oCMeca;
        }

        public override bool NotifyPropertyChanged(string propertyName)
        {
            if (SoilItemParent != null && SoilItemParent.ProjectDataFileParent != null) SoilItemParent.ProjectDataFileParent.IsModified = true;
            if (base.NotifyPropertyChanged(propertyName))
            {
                if (propertyName == "SDUL" || propertyName == "SLL")
                {
                    NotifyPropertyChanged("AWC");
                }
                else if (propertyName == "AWC" && SoilItemParent != null)
                {
                    SoilItemParent.NotifyPropertyChanged("TotalAWC");
                }
                return true;
            }
            return false;
        }
        
        public SoilItem SoilItemParent
        {
            get { return Parent as SoilItem; }
        }

        public override void CheckWarnings()
        {
            Clay = Clay;
            Kql = Kql;
            SSAT = SSAT;
            SDUL = SDUL;
            SLL = SLL; 
            Depth = Depth;
            NorgLayer = NorgLayer;
            Ko = Ko;
			Growth = Growth;
            Ramif = Ramif;
            ICMeca = ICMeca;
            OCMeca = OCMeca;
        }

        public override string WarningFileID
        {
            get
            {
                return (SoilItemParent!=null && SoilItemParent.ProjectDataFileParent != null) ? SoilItemParent.ProjectDataFileParent.ID : "?";
            }
        }

        public override string WarningItemName
        {
            get
            {
                return (SoilItemParent != null) ? SoilItemParent.Name + " " + Depth : "?";
            }
        }

        private bool checkBdTexture(double bulk, bool isTexture)
        {
            if(isTexture)
            {
                if (texture == "Very fine") return (bulk >= 1.1 && bulk <= 1.7);
                else if (texture == "Fine") return (bulk >= 1.0 && bulk <= 1.8);
                else if (texture == "Medium fine") return (bulk >= 1.2 && bulk <= 1.8);
                else if (texture == "Medium") return (bulk >= 1.2 && bulk <= 2.0);
                else if (texture == "Coarse") return (bulk >= 1.2 && bulk <= 2.0);
                else return true;
            }
            else
            {
                if (bulk != 0) return true;
                else return false;
            }
        }
    }
}
///</Behnam>
