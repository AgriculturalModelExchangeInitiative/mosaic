using System;
using System.Collections.Generic;
namespace Mosaic.Simulation;

public class FertilisationState
{
    private DateTime _currentDate;
    private int _unlimited;
    private Dictionary<string, DateTime> _stageDates = new Dictionary<string, DateTime>();
    private double _nni;
    private double _greenNitrogen;
    private double _greenDryMatter;
    private double _criticalNitrogen;
    private double _forecastRain;
    private double _appliedThisStep;
    private double _ammoniumFraction;
    private double _cumulativeNitrogen;
    private List<int> _stageApplied = new List<int>();

    /// <summary>
    /// Constructor of the FertilisationState component")
    /// </summary>
    public FertilisationState() { }


    public FertilisationState(FertilisationState toCopy, bool copyAll) // copy constructor
    {
        if (copyAll)
        {
            currentDate = toCopy.currentDate;
            unlimited = toCopy.unlimited;
            stageDates = toCopy.stageDates == null ? null : new Dictionary<string, DateTime>(toCopy.stageDates);
            nni = toCopy.nni;
            greenNitrogen = toCopy.greenNitrogen;
            greenDryMatter = toCopy.greenDryMatter;
            criticalNitrogen = toCopy.criticalNitrogen;
            forecastRain = toCopy.forecastRain;
            appliedThisStep = toCopy.appliedThisStep;
            ammoniumFraction = toCopy.ammoniumFraction;
            cumulativeNitrogen = toCopy.cumulativeNitrogen;
            stageApplied = toCopy.stageApplied == null ? null : new List<int>(toCopy.stageApplied);
        }
    }

    public DateTime currentDate
    {
        get { return this._currentDate; }
        set { this._currentDate= value; }
    }
    public int unlimited
    {
        get { return this._unlimited; }
        set { this._unlimited= value; }
    }
    public Dictionary<string, DateTime> stageDates
    {
        get { return this._stageDates; }
        set { this._stageDates= value; }
    }
    public double nni
    {
        get { return this._nni; }
        set { this._nni= value; }
    }
    public double greenNitrogen
    {
        get { return this._greenNitrogen; }
        set { this._greenNitrogen= value; }
    }
    public double greenDryMatter
    {
        get { return this._greenDryMatter; }
        set { this._greenDryMatter= value; }
    }
    public double criticalNitrogen
    {
        get { return this._criticalNitrogen; }
        set { this._criticalNitrogen= value; }
    }
    public double forecastRain
    {
        get { return this._forecastRain; }
        set { this._forecastRain= value; }
    }
    public double appliedThisStep
    {
        get { return this._appliedThisStep; }
        set { this._appliedThisStep= value; }
    }
    public double ammoniumFraction
    {
        get { return this._ammoniumFraction; }
        set { this._ammoniumFraction= value; }
    }
    public double cumulativeNitrogen
    {
        get { return this._cumulativeNitrogen; }
        set { this._cumulativeNitrogen= value; }
    }
    public List<int> stageApplied
    {
        get { return this._stageApplied; }
        set { this._stageApplied= value; }
    }
}
