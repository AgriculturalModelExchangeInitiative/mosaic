using System;
using System.ComponentModel;
using Mosaic.Checks;
using Mosaic.Project;
using System.Collections.Generic;

namespace Mosaic.Simulation
{

    /// <summary>The run's configuration: its options, as the components read them.</summary>
    public class RunConfiguration
    {
        #region Calc

        public static readonly double EPS = 0.00000001;
        public static void RoundZero(ref double toRound)
        {
            if (toRound > -EPS && toRound < EPS) toRound = 0;
        }
        #endregion

        #region Constructors

        /// <summary>
        /// A reader over the run's DEFINITIONS -- the varietal and non-varietal parameter files, the
        /// site, the soil, the management -- and nothing else.
        ///
        /// <para>It used to take a whole <c>SimulationRun</c> and reach the run through it. Of the six
        /// hundred odd accessors below, not one wanted the simulation: they all end at <c>Run.</c>
        /// something. The only exception was the weather FILE, which five parameter records read
        /// through <c>Universe_.Weather_</c>, so it is handed in beside the run rather than fetched
        /// from a live simulation.</para>
        ///
        /// <para>That is what makes this configuration rather than state: given the same files it
        /// answers the same way, on any day of any run, and it can be built before a simulation exists.
        /// </para>
        /// </summary>
        /// <param name="run">The run definition. Never null.</param>
        /// <param name="weather">The weather file, for the handful of parameters that need it.</param>
        public RunConfiguration(Run run, Weather weather = null)
        {
            Check.IsNotNull(run);
            Run = run;
            Weather = weather;
            CalculateFixphyll();
        }

        #endregion

        #region Properties

        ///<summary>
        ///Get the run definition. This is never null.
        ///</summary>
        public Run Run { get; private set; }

        // ------------------------------------------------------------------ what a MODEL may ask for
        //
        // THE FIVE THINGS ANYTHING OUTSIDE THIS CLASS ACTUALLY WANTED, and they were all reached for
        // through `link.Run.` -- so every parameters record in the simulation named the class that owns
        // the SEASON LOOP in order to look up a number. That is why Run appeared to know everything: not
        // the weather, not the sowing search, but the parameter table hanging off it.
        //
        // Forwarding here rather than there is not cosmetic. This class already forwards Run in some
        // six hundred places -- it IS the forwarding layer, that is its job. Doing it in one more place
        // means the models depend on the configuration, and the configuration depends on the run, in
        // that direction and no other. Adding a crop, or a phase, or a whole new orchestrator, no longer
        // requires knowing what a Run is.

        /// <summary>The parameter table: every calibrated constant, by name.</summary>
        public Dictionary<string, double> Parameters => Run.Parameters;

        /// <summary>Which model fills each slot. What an orchestrator factory reads to build a day.</summary>
        /// <summary>The value of each option of the model, by name: what <c>configuration.X</c> reads.</summary>
        public IReadOnlyDictionary<string, object> Options => Run.Options;

        /// <summary>Sowing, fertilisation, irrigation — what the operator decided.</summary>
        public ManagementItem Management => Run.ManagementDef;

        /// <summary>The treatment's environment: unlimited water, unlimited nitrogen, compensation.</summary>
        public EnvirotypingItem Envirotyping => Run.EnvirotypingDef;

        /// <summary>Where the field is: latitude, altitude, sowing window type.</summary>
        public SiteItem Site => Run.SiteDef;

        /// <summary>The soil profile as the file describes it: horizons, textures, water limits.</summary>
        public SoilItem Soil => Run.SoilDef;

        ///<summary>
        ///The weather file, when the caller had one to give. See the constructor.
        ///</summary>
        public Weather Weather { get; private set; }

        #endregion

        #region Parameters
        //MIN3P
        //MIN3P

        //TR - 06/22

       // protected bool PrintBeforeSowing{ get { return Run.OutputFormatDef.PrintBeforeSowing; }

//// Summary Outputs

//// Daily Outputs: Top Items
//// Daily Outputs 
//// Behnam: End

        //TR - 04/24

        //sdueri added parameters 2019-01-22


        //sdueri

        //sdueri added parameters for new soil component



        //sdueri




        //sdueri : added parameters for new soil component




        //end sdueri

        internal double FracStemWSC { get { try{ return Run.Parameters["FracStemWSC"]; } catch { throw new Exception("the parameter FracStemWSC was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}
        //sdueri 25/09/2019
        //replace LUE by pre-anthesis and post-anthesis LUE
        //sdueri

        internal double PexpL { get { try{ return Run.Parameters["PexpL"]; } catch { throw new Exception("the parameter PexpL was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}

        internal double PexpIN { get { try{ return Run.Parameters["PexpIN"]; } catch { throw new Exception("the parameter PexpIN was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}

        #region SF


        #endregion

        //Phyllochron PTQ 
        //maize parameters

        #endregion





        //Mujica 2022--------------------------------------------------------------------------
        //-------------------------------------------------------------------------------------


        //-------------------------------------------------------------------------------------Mujica 2022

        #region Parameters Maize

        //Width

        // Parameters that are non-genotypic in the model :


        #endregion

        #region Species
        private SoilProfileDescription _soilProfile;

        /// <summary>
        /// The soil as the components read it, worked out once from the soil file: its horizons, and their values over the
        /// uniform layers (<c>run.SoilProfile.X</c> in a component's input).
        /// </summary>
        public SoilProfileDescription SoilProfile => _soilProfile ??= new SoilProfileDescription(this);

        /// <summary>
        /// <b>THE source of the species, for the whole model</b>: the management's (<c>ManagementDef.Species</c>), by its
        /// name in the registry of the species (<see cref="Mosaic.Registry.SpeciesRegistry"/>). It picks the model's
        /// day, and the blackboard's <c>crop.species</c> is published from it rather than derived again.
        ///
        /// <para>It was a boolean, <c>SwitchMaize</c> — <c>Species == "Maize"</c> —, under which any other name ran as
        /// wheat. A management that says no species still runs the registry's first (wheat); one that says a species the
        /// registry does not know is refused.</para>
        ///
        /// <para>Not the same field as <c>ModelConfigurationItem.ShowSpecies</c>, which drives the former application's
        /// INTERFACE -- <c>CropParameterItem</c> still reads that one, and the two can disagree.</para>
        /// </summary>
        public string Species
        {
            get
            {
                var said = Run.ManagementDef.Species;
                var species = Mosaic.Registry.SpeciesRegistry.Model;
                if (string.IsNullOrWhiteSpace(said) && species.First != null) return species.First.Name;
                return species.Of(said)?.Name
                       ?? throw new System.InvalidOperationException($"The management “{Run.ManagementDef.Name}”: {species.Refusal(said)}");
            }
        }

        #endregion

        #region Parameters EB Hourly

        public double minDF { get { try { return Run.Parameters["minDF"]; } catch { throw new Exception("the parameter UpperFPAWgs was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } } }
        public double maxDF { get { try { return Run.Parameters["maxDF"]; } catch { throw new Exception("the parameter UpperFPAWgs was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } } }

        #endregion


        // the phyllochron fixed at sowing, which Crop.lai reads as run.FixPhyllUniversLink
        protected double Latitude { get { return Run.SiteDef.Latitude; } }
        protected DateTime FinalSowingDateFixPhyll { get { return Run.SowingDate; } }
        protected double P { get { try{ return Run.Parameters["P"]; } catch { throw new Exception("the parameter P was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}
        protected double Rp { get{ try { return Run.Parameters["Rp"]; } catch { throw new Exception("the parameter Rp was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}
        protected double SDws { get { try{ return Run.Parameters["SDws"]; } catch { throw new Exception("the parameter SDws was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}
        protected double SDsa_nh { get{ try { return Run.Parameters["SDsa_nh"]; } catch { throw new Exception("the parameter SDsa_sh was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } }}
        protected double SDsa_sh { get { try{ return Run.Parameters["SDsa_sh"]; }catch { throw new Exception("the parameter SDsa_sh was neither found in your varietal nor in your non varietal file nor in global non-varietal file"); } } }
        public double FixPhyllUniversLink { get; private set; }

        public void CalculateFixphyll()
        {
            var SowingDay = FinalSowingDateFixPhyll.DayOfYear;
            if (Latitude < 0)
            {
                if (SowingDay > SDsa_sh)
                {
                    FixPhyllUniversLink = P * (1 - Rp * Math.Min(SowingDay - SDsa_sh, SDws));
                }
                else FixPhyllUniversLink = P;
            }
            else
            {
                if (SowingDay < SDsa_nh)
                {
                    FixPhyllUniversLink = P * (1 - Rp * Math.Min(SowingDay, SDws));
                }
                else FixPhyllUniversLink = P;
            }
        }

    }

}

