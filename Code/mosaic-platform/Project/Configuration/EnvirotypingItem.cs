using System;
using System.Linq;
using System.Xml.Serialization;
using System.Collections.Generic;


namespace Mosaic.Project
{
    /// <summary>
    /// The conditions a treatment is run under: the stresses it lifts over the whole season, whether it probes each step
    /// without them (the columns “with unlimited …” of the outputs), the compensations and the temperature threshold. The
    /// envirotyping indices are lines of the project's outputs file.
    /// </summary>
    [Serializable]
    public class EnvirotypingItem : ProjectDataFileItemNoChild, IProjectItem
    {
        private string liftedStresses;
        /// <summary>
        /// The stresses this treatment lifts over the whole season, by the names the model gives them (<c>&lt;lifts&gt;</c>
        /// of its .model.xml: « water nitrogen heat » for the original model), separated by spaces; none when empty.
        /// </summary>
        public string LiftedStresses
        {
            get { return liftedStresses; }
            set { this.SetObject(ref liftedStresses, ref value, "LiftedStresses"); }
        }

        /// <summary>The names of <see cref="LiftedStresses"/>.</summary>
        public IReadOnlyList<string> Lifted() =>
            (liftedStresses ?? "").Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();

        private double maxTempThreshold;
        public double MaxTempThreshold
        {
            get { return maxTempThreshold; }
            set { this.SetStruct(ref maxTempThreshold, ref value, "MaxTempThreshold"); }
        }

        private double wCompensationLevel;
        public double WCompensationLevel
        {
            get { return wCompensationLevel; }
            set
            {
                this.SetStruct(ref wCompensationLevel, ref value, "WCompensationLevel");
                this.Assert(wCompensationLevel, d => d >= 0, "Level of water deficit compensation", ">=0", null);
            }
        }

        private double nCompensationLevel;
        public double NCompensationLevel
        {
            get { return nCompensationLevel; }
            set
            {
                this.SetStruct(ref nCompensationLevel, ref value, "NCompensationLevel");
                this.Assert(nCompensationLevel, d => d >= 0, "Level of N deficit compensation", ">=0", null);
            }
        }

        private bool doInteractions;
        public bool DoInteractions
        {
            get { return doInteractions; }
            set { this.SetStruct(ref doInteractions, ref value, "DoInteractions"); }
        }

        ///<summary>
        ///Create a new Envirotyping.
        ///</summary>
        public EnvirotypingItem(string name) : base(name)
        {
        }

        public EnvirotypingItem() : this("")
        {
        }

        public override void UpdatePath(string oldAbsolute, string newAbsolute)
        {
        }

        public override void CheckWarnings()
        {
        }
    }
}
