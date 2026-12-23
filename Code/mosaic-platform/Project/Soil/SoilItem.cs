///<Behnam>
using System;
using System.ComponentModel;
using System.Xml.Serialization;
using System.Linq.Expressions;
using System.IO;
using System.Collections.Generic;

namespace Mosaic.Project
{

    ///<summary>
    ///Soil values. 
    ///</summary>
    [Serializable, XmlInclude(typeof(SoilLayer))]
    public class SoilItem : ProjectDataFileItem1Child<SoilLayer, double, SoilLayerGenerator>, IProjectItem
    {
        private bool isKqlCalc;//
        private bool isKqlUsed;//
        private bool isOrgNCalc;//
        private double cton;//
        private double kq;//
        public double kopot;//
        private double noUser;//
        private double noEst;//
        private double microbialUseEfficiency;//
        private double maxMineralizationDepth;//
        private double caco3;//
        private double tRefMin;//
        private double asymTsoil;//
        private double kTsoil;//
        private double fracPotMinWP;
        private double actOrgN;
        private double clayContResp;
        private double pHResp;
        private double optpH;
        private double cNratioRespCoeff;
        private double optCNratio;
        private double cNSlope;
        private double cNintercept;
        private double caCO3resp;
        private double precRapeseed;
        private double precLegume;
        private double pH;//
        private double particleDensity;//
        private double fnx;//
        private double ammoniumMin;//
        private double pHminNit;//
        private double pHmaxNit;//
        private double tNitOpt;//
        private double scaleTnitOpt;//
        private double hminn;//
        private double hoptn;//
        private double minCDenit;//
        private double maxCDenit;//
        private double minDenitPot;//
        private double maxDenitPot;//
        private double halfSatFNO3denit;//
        private double tDenitOpt;//
        private double scaleTdenitOpt;//
        private double wfpsc;//
        private double pHminDenit;//
        private double pHmaxDenit;//
        private double maxDepthDenit;//

        //TR - 01/23
        private bool propEachLayers;
        private string textureClassificationSystem;
        private string textureClass;
        private string swrc;
        private double residualWatUser;
        private double residualWatEst;
        private double saturatedWatUser;
        private double saturatedWatEst;
        private double alphaUser;
        private double alphaEst;
        private double nUser;
        private double nEst;
        private double airEntryWatPotUser;
        private double airEntryWatPotEst;
        private double bUser;
        private double bEst;

        //TR - 06/24
        private double albedo;
        private string hydraulicStrategy;
        private bool estimateHydraulicProperties;
        private bool calcKoRate;

        public bool PropEachLayers
        {
            get { return propEachLayers; }
            set { this.SetStruct(ref propEachLayers, ref value, "PropEachLayers"); }
        }

        public bool EstimateHydraulicProperties
        {
            get { return estimateHydraulicProperties; }
            set { this.SetStruct(ref estimateHydraulicProperties, ref value, "EstimateHydraulicProperties"); }
        }

        public string TextureClassificationSystem
        {
            get { return textureClassificationSystem; }
            set { this.SetObject(ref textureClassificationSystem, ref value, "TextureClassificationSystem"); }
        }

        public string TextureClass
        {
            get { return textureClass; }
            set { this.SetObject(ref textureClass, ref value, "TextureClass"); }
        }

        public string Swrc
        {
            get { return swrc; }
            set { this.SetObject(ref swrc, ref value, "Swrc"); }
        }

        public double ResidualWat
        {
            get
            {
                return Math.Round(residualWatUser, 5);
            }
            set
            {
                this.SetStruct(ref residualWatUser, ref value, "ResidualWatUser");
            }
        }

        public double ResidualWatUser
        {
            get { return residualWatUser; }
            set { this.SetStruct(ref residualWatUser, ref value, "ResidualWatUser"); }
        }

        public double ResidualWatEst
        {
            get { return residualWatEst; }
            set { this.SetStruct(ref residualWatEst, ref value, "ResidualWatEst"); }
        }

        public double SaturatedWat
        {
            get
            {
                return Math.Round(saturatedWatUser, 5);
            }
            set
            {
                this.SetStruct(ref saturatedWatUser, ref value, "SaturatedWatUser");
            }
        }

        public double SaturatedWatUser
        {
            get { return saturatedWatUser; }
            set { this.SetStruct(ref saturatedWatUser, ref value, "SaturatedWatUser"); }
        }

        public double SaturatedWatEst
        {
            get { return saturatedWatEst; }
            set { this.SetStruct(ref saturatedWatEst, ref value, "SaturatedWatEst"); }
        }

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

        public double AirEntryWatPot
        {
            get
            {
                if (HydraulicStrategy == "Class PTFs" || HydraulicStrategy == "Swrc") return Math.Round(airEntryWatPotEst, 5);
                else return Math.Round(airEntryWatPotUser, 5);
            }
            set
            {
                if (HydraulicStrategy == "Class PTFs" || HydraulicStrategy == "Swrc") this.SetStruct(ref airEntryWatPotEst, ref value, "AirEntryWatPotEst");
                else this.SetStruct(ref airEntryWatPotUser, ref value, "AirEntryWatPotUser");
            }
        }

        public double AirEntryWatPotUser
        {
            get { return airEntryWatPotUser; }
            set { this.SetStruct(ref airEntryWatPotUser, ref value, "AirEntryWatPotUser"); }
        }

        public double AirEntryWatPotEst
        {
            get { return airEntryWatPotEst; }
            set { this.SetStruct(ref airEntryWatPotEst, ref value, "AirEntryWatPotEst"); }
        }

        public double B
        {
            get
            {
                if (HydraulicStrategy == "Class PTFs" || HydraulicStrategy == "Swrc") return Math.Round(bEst, 5);
                else return Math.Round(bUser, 5);
            }
            set
            {
                if (HydraulicStrategy == "Class PTFs" || HydraulicStrategy == "Swrc") this.SetStruct(ref bEst, ref value, "BEst");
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

        private bool moisturePointsFromSwrc;
        public bool MoisturePointsFromSwrc
        {
            get { return moisturePointsFromSwrc; }
            set { this.SetStruct(ref moisturePointsFromSwrc, ref value, "MoisturePointsFromSwrc"); }
        }

        public double Albedo
        {
            get { return albedo; }
            set { this.SetStruct(ref albedo, ref value, "Albedo"); }
        }

        public string HydraulicStrategy
        {
            get { return hydraulicStrategy; }
            set { this.SetObject(ref hydraulicStrategy, ref value, "HydraulicStrategy"); }
        }

        public bool CalcKoRate
        {
            get { return calcKoRate; }
            set { this.SetStruct(ref calcKoRate, ref value, "CalcKoRate"); }
        }
        ///<Behnam>
        public bool IsKqCalcStatic;
        ///<Sibylle>
        public double KopotStatic;
        public double ActOrgNStatic;
        public double ClayContRespStatic;
        public double PHRespStatic;
        public double PHStatic;
        public double OptpHStatic;
        public double CNSlopeStatic;
        public double CNratioRespCoeffStatic;
        public double CtonStatic;
        public double OptCNratioStatic;
        public double CNinterceptStatic;
        public double CaCO3respStatic;
        public double Caco3Static;
        public double NoStatic;
        public double MaxMineralizationDepthStatic;

        ///<summary>
        ///Get or set Soil isOrgNCalc.
        ///</summary>
        public bool IsKqlCalc
        {
            get {
                IsKqCalcStatic = isKqlCalc;
                return isKqlCalc; }
            set { this.SetStruct(ref isKqlCalc, ref value, "IsKqlCalc"); }
        }

        ///<summary>
        ///Get or set Soil IsKqlUsed.
        ///</summary>
        public bool IsKqlUsed
        {
            get { return isKqlUsed; }
            set { this.SetStruct(ref isKqlUsed, ref value, "IsKqlUsed"); }
        }

        ///<summary>
        ///Get or set Soil isOrgNCalc.
        ///</summary>
        public bool IsOrgNCalc
        {
            get { return isOrgNCalc; }
            set { this.SetStruct(ref isOrgNCalc, ref value, "IsOrgNCalc"); }
        }

        ///<summary>
        ///Get or set Soil C:N.
        ///</summary>
        public double CtoN
        {
            get {
                CtonStatic = cton;
                return cton; }
            set
            {
                this.SetStruct(ref cton, ref value, "CtoN");
                this.Assert(cton, d => d > 0 && d <= 40, "C:N ratio", ">0 and <=40", null);
            }
        }

        ///<summary>
        ///Get or set Soil bulk density.
        ///</summary>
        public double Bd
        {
            get 
            {
                double bd = 0.0, depthLastLayer = 0.0;
                foreach (SoilLayer layer in Layers)
                {
                    bd += layer.Bd * (layer.Depth - depthLastLayer);
                    depthLastLayer = layer.Depth;
                }
                if (bd <= 0.0) return 1.4;
                return bd / depthLastLayer; 
            }
        }

        ///<summary>
        ///Get or set Soil gravel content.
        ///</summary>
        ///<summary>
        ///Get or set Soil gravel content.
        ///</summary>
        public double Gravel
        {
            get
            {
                double res = 0.0, depthLastLayer = 0.0;
                foreach (SoilLayer layer in Layers)
                {
                    res += layer.Gravel * (layer.Depth - depthLastLayer) ;
                    depthLastLayer = layer.Depth;
                }
                if (res <= 0.0) return 17.0;
                return res / depthLastLayer;
            }
        }

        ///<summary>
        ///Get or set Soil Kq.
        ///</summary>
        public double Kq 
        {
            get
            {

                    kq = Math.Round(kq, 5);
                return kq;
            }
            set 
            {
                this.SetStruct(ref kq, ref value, "Kq");
                this.Assert(kq, d => d >= 0 && d <= 1, "Percolation coefficient", "=>0 and <=1", null);
            }
        }

        ///<summary>
        ///Get or set potential mineralization rate.
        ///</summary>
        public double Kopot
        {
            get {
                KopotStatic = kopot;
                return kopot; }
            set
            {
                this.SetStruct(ref kopot, ref value, "Kopot");
                this.Assert(kopot, d => d > 0 && d <= 1, "Potential mineralization rate", ">0 and <=1", null);
            }
        }

        public double No
        {
            get
            {
                if (isOrgNCalc)
                {
                    NoStatic = noEst;
                    return noEst;
                }
                else
                {
                    NoStatic = noUser;
                    return noUser;
                }
            }
            set
            {
                if (isOrgNCalc) this.SetStruct(ref noEst, ref value, "NoEst");
                else this.SetStruct(ref noUser, ref value, "NoUser");
                this.Assert(noUser, d => d > 0, "Organic N down to max depth of mineralisation", ">0", null);
            }
        }

        public double NoUser
        {
            get { return noUser; }
            set { this.SetStruct(ref noUser, ref value, "NoUser"); }
        }

        public double NoEst
        {
            get 
            {
                double  lastLayerDepth = 0.0, weight = 0.0, res=0;
                foreach(SoilLayer layer in Layers)
                {

                    if (layer.Depth < maxMineralizationDepth)
                    {
                        
                         res += /*weight **/ (( layer.COrg / 100 / cton) * ((layer.Depth - lastLayerDepth) * 1e6 * layer.Bd * (1 - ( layer.Gravel / 100))));
                   }
                    else {

                        res += /*weight **/ ((layer.COrg / 100 / cton) * ((maxMineralizationDepth - lastLayerDepth) * 1e6 * layer.Bd * (1 - (layer.Gravel / 100))));
                        break;
                    }
  
                    lastLayerDepth = layer.Depth;
                }

                noEst = Math.Round(res, 1);

                return noEst;
            } 
            set { this.SetStruct(ref noEst, ref value, "NoEst"); }
        }

        ///<summary>
        ///Get or set Microbial Use Efficiency
        ///<summary>
        public double MicrobialUseEfficiency
        {
            get { return microbialUseEfficiency; }
            set { this.SetStruct(ref microbialUseEfficiency, ref value, "MicrobialUseEfficiency"); }
        }

        ///<summary>
        ///Get or set maximum mineralization depth
        ///<summary>
        public double MaxMineralizationDepth
        {
            get
            {
                MaxMineralizationDepthStatic = maxMineralizationDepth;
                return maxMineralizationDepth;
            }
            set { this.SetStruct(ref maxMineralizationDepth, ref value, "MaxMineralizationDepth"); }
        }

        ///<summary>
        ///Get or set soil Caco3 concentration
        ///<summary>
        public double Caco3
        {
            get {
                Caco3Static = caco3;
                return caco3; }
            set { this.SetStruct(ref caco3, ref value, "Caco3"); }
        }

        ///<summary>
        ///Get or set reference temperature for mineralization
        ///<summary>
        public double TRefMin
        {
            get { return tRefMin; }
            set { this.SetStruct(ref tRefMin, ref value, "TRefMin"); }
        }

        ///<summary>
        ///Get or set the asymptotic value of N mineralization temperature response
        ///<summary>
        public double AsymTsoil
        {
            get { return asymTsoil; }
            set { this.SetStruct(ref asymTsoil, ref value, "AsymTsoil"); }
        }

        ///<summary>
        ///Get or set the temperature coefficient of N mineralization 
        ///<summary>
        public double KTsoil
        {
            get { return kTsoil; }
            set { this.SetStruct(ref kTsoil, ref value, "KTsoil"); }
        }

        ///<summary>
        ///Get or set the fraction of potential mineralization rate at wilting point
        ///<summary>
        public double FracPotMinWP
        {
            get { return fracPotMinWP; }
            set { this.SetStruct(ref fracPotMinWP, ref value, "FracPotMinWP"); }
        }

        ///<summary>
        ///Get or set the fraction of active organic N in total organic N
        ///<summary>
        public double ActOrgN
        {
            get {
                ActOrgNStatic = actOrgN;
                return actOrgN; }
            set { this.SetStruct(ref actOrgN, ref value, "ActOrgN"); }
        }

        ///<summary>
        ///Get or set the response of N mineralization rate to clay content
        ///<summary>
        public double ClayContResp
        {
            get {
                ClayContRespStatic = clayContResp;
                return clayContResp; }
            set { this.SetStruct(ref clayContResp, ref value, "ClayContResp"); }
        }

        ///<summary>
        ///Get or set the response of N mineralization rate to pH
        ///<summary>
        public double PHResp
        {
            get {
                PHRespStatic = pHResp;
                return pHResp; }
            set { this.SetStruct(ref pHResp, ref value, "PHResp"); }
        }

        ///<summary>
        ///Get or set the optimal pH for N mineralization
        ///<summary>
        public double OptpH
        {
            get {
                OptpHStatic = optpH;
                return optpH; }
            set { this.SetStruct(ref optpH, ref value, "OptpH"); }
        }

        ///<summary>
        ///Get or set the response of N mineralization rate to C/N ratio
        ///<summary>
        public double CNratioRespCoeff
        {
            get {
                CNratioRespCoeffStatic = cNratioRespCoeff;
                return cNratioRespCoeff; }
            set { this.SetStruct(ref cNratioRespCoeff, ref value, "CNratioRespCoeff"); }
        }

        ///<summary>
        ///Get or set the optimal C/n ratio for N mineralization
        ///<summary>
        public double OptCNratio
        {
            get {
                OptCNratioStatic = optCNratio;
                return optCNratio; }
            set { this.SetStruct(ref optCNratio, ref value, "OptCNratio"); }
        }

        ///<summary>
        ///Get or set the slope of the C/N response
        ///<summary>
        public double CNSlope
        {
            get {
                CNSlopeStatic = cNSlope;
                return cNSlope; }
            set { this.SetStruct(ref cNSlope, ref value, "CNSlope"); }
        }

        ///<summary>
        ///Get or set the intercept of the C/N response
        ///<summary>
        public double CNintercept
        {
            get {
                CNinterceptStatic = cNintercept;
                return cNintercept; }
            set { this.SetStruct(ref cNintercept, ref value, "CNintercept"); }
        }

        ///<summary>
        ///Get or set the response of N mineralization rate to CaCO3
        ///<summary>
        public double CaCO3resp
        {
            get {
                CaCO3respStatic = caCO3resp;
                return caCO3resp; }
            set { this.SetStruct(ref caCO3resp, ref value, "CaCO3resp"); }
        }

        ///<summary>
        ///Get or set the response of N mineralization rate to rapseed preceding
        ///<summary>
        public double PrecRapeseed
        {
            get { return precRapeseed; }
            set { this.SetStruct(ref precRapeseed, ref value, "PrecRapeseed"); }
        }

        ///<summary>
        ///Get or set the response of N mineralization rate to legume preceding
        ///<summary>
        public double PrecLegume
        {
            get { return precLegume; }
            set { this.SetStruct(ref precLegume, ref value, "PrecLegume"); }
        }

        public double TotalAWC
        {
            get
            {
                var nbLayer = Layers.Count;
                double totalAWC = 0;
                for (var i = 0; i < nbLayer; ++i)
                {
                    totalAWC += Layers[i].AWC;
                }
                return Math.Round(totalAWC,1);
            }
        }

        ///<summary>
        ///Get or set the soil pH
        ///<summary>
        public double PH
        {
            get {
                PHStatic = pH;
                return pH; }
            set
            {
                this.SetStruct(ref pH, ref value, "PH");
                this.Assert(pH, d => d >= 0 && d <= 14, "pH", "=>0 and <=14", null);
            }
        }

        ///<summary>
        ///Get or set the particle density of soil
        ///<summary>
        public double ParticleDensity
        {
            get { return particleDensity; }
            set
            {  this.SetStruct(ref particleDensity, ref value, "ParticleDensity");
            this.Assert(particleDensity, d => d >= 2.4 && d <= 2.8, "particleDensity", "=>2.4 and <=2.8", null);
            }
        }

        public double Fnx
        {
            get { return fnx; }
            set
            { this.SetStruct(ref fnx, ref value, "Fnx");  }
        }

        public double AmmoniumMin
        {
            get { return ammoniumMin; }
            set
            { this.SetStruct(ref ammoniumMin, ref value, "AmmoniumMin"); }
        }

        public double PHminNit
        {
            get { return pHminNit; }
            set
            { this.SetStruct(ref pHminNit, ref value, "PHminNit"); }
        }

        public double PHmaxNit
        {
            get { return pHmaxNit; }
            set
            { this.SetStruct(ref pHmaxNit, ref value, "PHmaxNit"); }
        }

        public double TNitOpt
        {
            get { return tNitOpt; }
            set
            { this.SetStruct(ref tNitOpt, ref value, "TNitOpt"); }
        }

        public double ScaleTnitOpt
        {
            get { return scaleTnitOpt; }
            set
            { this.SetStruct(ref scaleTnitOpt, ref value, "ScaleTnitOpt"); }
        }

        public double Hminn
        {
            get { return hminn; }
            set
            { this.SetStruct(ref hminn, ref value, "Hminn"); }
        }

        public double Hoptn
        {
            get { return hoptn; }
            set
            { this.SetStruct(ref hoptn, ref value, "Hoptn"); }
        }

        public double MinCDenit
        {
            get { return minCDenit; }
            set
            { this.SetStruct(ref minCDenit, ref value, "MinCDenit"); }
        }

        public double MaxCDenit
        {
            get { return maxCDenit; }
            set
            { this.SetStruct(ref maxCDenit, ref value, "MaxCDenit"); }
        }

        public double MinDenitPot
        {
            get { return minDenitPot; }
            set
            { this.SetStruct(ref minDenitPot, ref value, "MinDenitPot"); }
        }

        public double MaxDenitPot
        {
            get { return maxDenitPot; }
            set
            { this.SetStruct(ref maxDenitPot, ref value, "MaxDenitPot"); }
        }
        
        public double HalfSatFNO3denit
        {
            get { return halfSatFNO3denit; }
            set
            { this.SetStruct(ref halfSatFNO3denit, ref value, "HalfSatFNO3denit"); }
        }

        public double TDenitOpt
        {
            get { return tDenitOpt; }
            set
            { this.SetStruct(ref tDenitOpt, ref value, "TDenitOpt"); }
        }

        public double ScaleTdenitOpt
        {
            get { return scaleTdenitOpt; }
            set
            { this.SetStruct(ref scaleTdenitOpt, ref value, "ScaleTdenitOpt"); }
        }

        public double Wfpsc
        {
            get { return wfpsc; }
            set
            { this.SetStruct(ref wfpsc, ref value, "Wfpsc"); }
        }

        public double PHminDenit
        {
            get { return pHminDenit; }
            set
            { this.SetStruct(ref pHminDenit, ref value, "PHminDenit"); }
        }

        public double PHmaxDenit
        {
            get { return pHmaxDenit; }
            set
            { this.SetStruct(ref pHmaxDenit, ref value, "PHmaxDenit"); }
        }

        ///<summary>
        ///Get or set the maximum depth of denitrification
        ///<summary>
        public double MaxDepthDenit
        {
            get { return maxDepthDenit; }
            set
            { this.SetStruct(ref maxDepthDenit, ref value, "MaxDepthDenit"); }
        }

        private bool isDailyWPotUsed;
        public bool IsDailyWPotUsed
        {
            get { return isDailyWPotUsed; }
            set
            {
                this.SetStruct(ref isDailyWPotUsed, ref value, "IsDailyWPotUsed");
            }
        }

        private string wPotFN;
        public string wPotFileName
        {
            get { return wPotFN; }
            set
            {
                this.SetObject(ref wPotFN, ref value, "wPotFileName");
            }
        }

        ///<summary>
        ///Contains all Layer instances.
        ///</summary>
        [XmlIgnore]
        public BaseBindingList<SoilLayer> Layers { get { return BindingItems1; } }

        public SoilLayer[] LayersArray
        {
            get { return BindingItemsArray1; }
            set { BindingItemsArray1 = value; }

        }

        ///<summary>
        ///Create a new Soil.
        ///</summary>
        public SoilItem(string name)
            : base(name)
        {
            wPotFileName = "";
            IsKqlUsed = false;
            IsKqlCalc = false;
            IsOrgNCalc = false;		  
            CtoN = 10;
            Albedo = 0.23;
            HydraulicStrategy = "Manually";
            TextureClassificationSystem = "HYPRES";
            TextureClass = "Medium";
            EstimateHydraulicProperties = false;
            Kq = Math.Round(1.0271 - 0.000302 * (900), 5);
            Kopot = 3.41 / 10000.0;
            No = 800.0;
            ActOrgN = 0.35;
            MicrobialUseEfficiency = 0.5;
            MaxMineralizationDepth = 0.4;
            Caco3 = 0;//
            ClayContResp = 2.519;
            PHResp = 0.112;
            OptpH = 8.5;
            CNratioRespCoeff = 0.06;
            OptCNratio = 11;
            CNSlope = 0.8;
            CNintercept = 0.2;
            CaCO3resp = 1.114;
            PrecRapeseed = 0.497;
            PrecLegume = 0.494;
            TRefMin = 15;//
            AsymTsoil = 25;//
            KTsoil = 0.12;//
            FracPotMinWP = 0.53;
            PH = 6.5;
            ParticleDensity = 2.6;
            Fnx = 0.8;
            AmmoniumMin = 1;
            PHminNit = 4;
            PHmaxNit = 7.2;
            TNitOpt = 32.5;
            ScaleTnitOpt = 16;
            Hminn = 0.3;
            Hoptn = 0.9;
            MinCDenit = 1;
            MaxCDenit = 6;
            MinDenitPot = 1;
            MaxDenitPot = 20;
            HalfSatFNO3denit = 148;
            TDenitOpt = 47;
            ScaleTdenitOpt = 25;
            Wfpsc = 0.6;
            PHminDenit = 5.6;
            PHmaxDenit = 9.2;
            MaxDepthDenit = 0.2;
            BindingItems1.ListChanged += BindingItems1ListChanged;
        }

        void BindingItems1ListChanged(object sender, ListChangedEventArgs e)
        {
            if (e.ListChangedType == ListChangedType.ItemAdded
                || (e.ListChangedType == ListChangedType.ItemChanged && e.PropertyDescriptor != null && e.PropertyDescriptor.Name == "Depth")
                || e.ListChangedType == ListChangedType.Reset)
            {
                NotifyPropertyChanged("TotalAWC");
            }
            if (e.ListChangedType == ListChangedType.ItemDeleted
                || e.ListChangedType == ListChangedType.ItemMoved)
            {
                NotifyPropertyChanged("TotalAWC");
            }
        }

        public SoilItem()
            : this("")
        {
        }

        public override void UpdatePath(string oldAbsolute, string newAbsolute)
        {
        }

        public override void CheckWarnings()
        {
            base.CheckWarnings();
            IsKqlUsed = IsKqlUsed;
            IsKqlCalc = IsKqlCalc;
            IsOrgNCalc = IsOrgNCalc;							  
            CtoN = CtoN;
            Albedo = Albedo; 
            HydraulicStrategy = HydraulicStrategy;
            TextureClassificationSystem = TextureClassificationSystem;
            TextureClass = TextureClass;
            EstimateHydraulicProperties = EstimateHydraulicProperties;
            Kq = Kq;
            Kopot = Kopot;
            No = No;
            MicrobialUseEfficiency = MicrobialUseEfficiency;
            MaxMineralizationDepth = MaxMineralizationDepth;
            Caco3 = Caco3;//
            TRefMin = TRefMin;
            AsymTsoil = AsymTsoil;//
            KTsoil = KTsoil;//
            FracPotMinWP = FracPotMinWP;
            ActOrgN = ActOrgN;
            ClayContResp = ClayContResp;
            PHResp = PHResp;
            OptpH = OptpH;
            CNratioRespCoeff = CNratioRespCoeff;
            OptCNratio = OptCNratio;
            CNSlope = CNSlope;
            CNintercept = CNintercept;
            CaCO3resp = CaCO3resp;
            PrecRapeseed = PrecRapeseed;
            PrecLegume = PrecLegume;
            PH = PH;
            ParticleDensity = ParticleDensity;
            Fnx = Fnx;
            AmmoniumMin = AmmoniumMin;
            PHminNit = PHminNit;
            PHmaxNit = PHmaxNit;
            TNitOpt = TNitOpt;
            ScaleTnitOpt = ScaleTnitOpt;
            Hminn = Hminn;
            Hoptn = Hoptn;
            MinCDenit = MinCDenit;
            MaxCDenit = MaxCDenit;
            MinDenitPot = MinDenitPot;
            MaxDenitPot = MaxDenitPot;
            HalfSatFNO3denit = HalfSatFNO3denit;
            TDenitOpt = TDenitOpt;
            ScaleTdenitOpt = ScaleTdenitOpt;
            Wfpsc = Wfpsc;
            PHminDenit = PHminDenit;
            PHmaxDenit = PHmaxDenit;
            MaxDepthDenit = MaxDepthDenit;
            
        }
    }

    [Serializable]
    public class SoilLayerGenerator : ChildKeyGeneratorSorted<SoilLayer, double>
    {
        public override bool Selectable
        {
            get { return false; }
        }
        public override bool Sorted
        {
            get { return true; }
        }

        public override bool NullSelectable
        {
            get { return false; }
        }

        public override string KeyPropertyName
        {
            get { return "Depth"; }
        }

        public override Func<SoilLayer, double> KeySelector
        {
            get { return soilLayer => soilLayer.Depth; }
        }

        public override Func<SoilLayer, double, double> KeySetter
        {
            get { return delegate(SoilLayer soilLayer, double depth) { soilLayer.Depth = depth; return depth; }; }
        }

        public override void CreateNullSelectable(BaseBindingList<SoilLayer> selectable)
        {
            throw new NotImplementedException();
        }
    }
}

///</Behnam>
