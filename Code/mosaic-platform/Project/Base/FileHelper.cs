using System;
using System.IO;

namespace Mosaic.Project
{
    public static class FileHelper
    {
        
         public static string GetAbsolute(string referenceFile, string relativeFile)
        {
            if (!string.IsNullOrEmpty(relativeFile))
            {
                relativeFile = relativeFile.Replace('\\', Path.DirectorySeparatorChar)
                                           .Replace('/', Path.DirectorySeparatorChar);
            }
            
            if (relativeFile != "?" && relativeFile != "?\\?" && relativeFile != "?/?")
            {
                var absoluteFile = relativeFile;
                if (!String.IsNullOrEmpty(referenceFile)
                    && referenceFile != "?" && referenceFile != "?\\?"
                    && !Path.IsPathRooted(relativeFile))
                {
                    try 
                    {
                        var uri = new Uri(new Uri(referenceFile), relativeFile);
                        absoluteFile = uri.LocalPath; 
                    }
                    catch
                    {

                        absoluteFile = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(referenceFile), relativeFile));
                    }
                }
                return absoluteFile;
            }
            return relativeFile;
        }

        public static string GetRelative(string referenceFile, string absoluteFile)
        {
            if (absoluteFile != "?" && absoluteFile != "?\\?" && absoluteFile != "?/?")
            {

                var relativeFile = absoluteFile;
                if (!String.IsNullOrEmpty(referenceFile)
                    && referenceFile != "?" && referenceFile != "?\\?"
                    && Path.IsPathRooted(absoluteFile))
                {
                    var uri = new Uri(referenceFile);
                    var realtiveUri = uri.MakeRelativeUri(new Uri(absoluteFile));
                    
                    relativeFile = Uri.UnescapeDataString(realtiveUri.OriginalString)
                        .Replace('/', Path.DirectorySeparatorChar);
                }
                return relativeFile;
            }
            return absoluteFile;
        }

        public static string GetProjectAbsoluteFileName(this IProjectItem projectFileItem, string relativeFileName)
        {
            var projectFile = ProjectFile.This;
            if (projectFile != null && relativeFileName != "?")
            {
                return projectFile.GetAbsoluteFileName(relativeFileName);
            }
            return relativeFileName;
        }

        public static string GetProjectRelativeFileName(this IProjectItem projectFileItem, string absoluteFileName)
        {
            var projectFile = ProjectFile.This;
            if (projectFile != null && absoluteFileName != "?")
            {
                return projectFile.GetRelativeFileName(absoluteFileName);
            }
            return absoluteFileName;
        }
    }
}
