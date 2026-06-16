using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using OneOffCommands.Helpers;
using System;
using System.Globalization;
using System.IO;

namespace OneOffCommands.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class ExportElementsToCsvCommand : IExternalCommand
    {
        private const string DialogTitle = "Export Elements To CSV";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uiDocument = commandData.Application.ActiveUIDocument;

                if (uiDocument == null)
                {
                    message = "Active Revit document is not available.";
                    Autodesk.Revit.UI.TaskDialog.Show(DialogTitle, message);
                    return Result.Failed;
                }

                Document document = uiDocument.Document;

                if (document == null || document.ActiveView == null)
                {
                    message = "Document or active view is not available.";
                    Autodesk.Revit.UI.TaskDialog.Show(DialogTitle, message);
                    return Result.Failed;
                }

                string filePath = SelectOutputCsvFile(document);

                if (string.IsNullOrWhiteSpace(filePath))
                {
                    return Result.Cancelled;
                }

                int exportedCount = 0;
                int elementErrorCount = 0;

                using (StreamWriter writer = SimpleCsvHelper.CreateUtf8Writer(filePath))
                {
                    // CSV column order is fixed because the import command validates rows by these header names.
                    SimpleCsvHelper.WriteRow(
                        writer,
                        "UniqueId",
                        "ElementId",
                        "Category",
                        "TypeName",
                        "LevelName",
                        "ElementName",
                        "BoundingBoxMinX",
                        "BoundingBoxMinY",
                        "BoundingBoxMinZ",
                        "BoundingBoxMaxX",
                        "BoundingBoxMaxY",
                        "BoundingBoxMaxZ",
                        "ManualMatch",
                        "Comment");

                    FilteredElementCollector collector = new FilteredElementCollector(document);
                    collector.WhereElementIsNotElementType();

                    // Main export loop. Each element is isolated in try/catch so one bad element does not stop the full export.
                    foreach (Element element in collector)
                    {
                        try
                        {
                            BoundingBoxXYZ boundingBox;

                            if (!ShouldExportElement(element, document.ActiveView, out boundingBox))
                            {
                                continue;
                            }

                            SimpleCsvHelper.WriteRow(
                                writer,
                                GetSafeText(element.UniqueId),
                                GetElementIdText(element),
                                GetCategoryName(element),
                                GetTypeName(document, element),
                                GetLevelName(document, element),
                                GetElementName(element),
                                FormatDouble(boundingBox.Min.X),
                                FormatDouble(boundingBox.Min.Y),
                                FormatDouble(boundingBox.Min.Z),
                                FormatDouble(boundingBox.Max.X),
                                FormatDouble(boundingBox.Max.Y),
                                FormatDouble(boundingBox.Max.Z),
                                "0",
                                string.Empty);

                            exportedCount++;
                        }
                        catch
                        {
                            elementErrorCount++;
                        }
                    }
                }

                Autodesk.Revit.UI.TaskDialog.Show(
                    DialogTitle,
                    "Export completed." + Environment.NewLine +
                    "Exported elements: " + exportedCount + Environment.NewLine +
                    "Skipped elements with errors: " + elementErrorCount + Environment.NewLine +
                    "CSV file:" + Environment.NewLine + filePath);

                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = exception.Message;
                Autodesk.Revit.UI.TaskDialog.Show(DialogTitle, "Export failed:" + Environment.NewLine + exception.Message);
                return Result.Failed;
            }
        }

        private static string SelectOutputCsvFile(Document document)
        {
            string defaultFileName = MakeSafeFileName(document.Title) + "_elements.csv";

            using (System.Windows.Forms.SaveFileDialog dialog = new System.Windows.Forms.SaveFileDialog())
            {
                dialog.Title = "Select CSV export file";
                dialog.Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*";
                dialog.FileName = defaultFileName;
                dialog.AddExtension = true;
                dialog.DefaultExt = "csv";
                dialog.OverwritePrompt = true;
                dialog.RestoreDirectory = true;

                System.Windows.Forms.DialogResult result = dialog.ShowDialog();

                if (result != System.Windows.Forms.DialogResult.OK)
                {
                    return string.Empty;
                }

                return dialog.FileName;
            }
        }

        private static bool ShouldExportElement(Element element, View activeView, out BoundingBoxXYZ boundingBox)
        {
            boundingBox = null;

            if (element == null)
            {
                return false;
            }

            // Filter out non-physical and unsupported Revit objects before writing the CSV row.
            if (element is ElementType ||
                element is View ||
                element is ViewSheet ||
                element is ViewSchedule ||
                element is RevitLinkInstance ||
                element is ImportInstance ||
                element is Level ||
                element is Grid ||
                element is SpatialElement)
            {
                return false;
            }

            if (element.Category == null || element.Category.CategoryType != CategoryType.Model)
            {
                return false;
            }

            if (element.ViewSpecific)
            {
                return false;
            }

            boundingBox = GetBoundingBox(element, activeView);

            if (boundingBox == null)
            {
                return false;
            }

            return true;
        }

        private static BoundingBoxXYZ GetBoundingBox(Element element, View activeView)
        {
            BoundingBoxXYZ boundingBox = null;

            try
            {
                boundingBox = element.get_BoundingBox(null);
            }
            catch
            {
                boundingBox = null;
            }

            if (boundingBox != null)
            {
                return boundingBox;
            }

            try
            {
                if (activeView != null)
                {
                    boundingBox = element.get_BoundingBox(activeView);
                }
            }
            catch
            {
                boundingBox = null;
            }

            return boundingBox;
        }

        private static string GetCategoryName(Element element)
        {
            if (element == null || element.Category == null)
            {
                return string.Empty;
            }

            return GetSafeText(element.Category.Name);
        }

        private static string GetTypeName(Document document, Element element)
        {
            if (document == null || element == null)
            {
                return string.Empty;
            }

            try
            {
                ElementId typeId = element.GetTypeId();

                if (typeId == null || typeId == ElementId.InvalidElementId)
                {
                    return string.Empty;
                }

                Element typeElement = document.GetElement(typeId);

                if (typeElement == null)
                {
                    return string.Empty;
                }

                return GetSafeText(typeElement.Name);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetLevelName(Document document, Element element)
        {
            if (document == null || element == null)
            {
                return string.Empty;
            }

            string levelName = GetLevelNameById(document, element.LevelId);

            if (!string.IsNullOrWhiteSpace(levelName))
            {
                return levelName;
            }

            // Fallback level detection for common family and system elements that do not expose Element.LevelId.
            BuiltInParameter[] levelParameters =
            {
                BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM,
                BuiltInParameter.FAMILY_LEVEL_PARAM,
                BuiltInParameter.SCHEDULE_LEVEL_PARAM,
                BuiltInParameter.WALL_BASE_CONSTRAINT,
                BuiltInParameter.LEVEL_PARAM
            };

            for (int i = 0; i < levelParameters.Length; i++)
            {
                try
                {
                    Parameter parameter = element.get_Parameter(levelParameters[i]);

                    if (parameter == null)
                    {
                        continue;
                    }

                    if (parameter.StorageType == StorageType.ElementId)
                    {
                        levelName = GetLevelNameById(document, parameter.AsElementId());

                        if (!string.IsNullOrWhiteSpace(levelName))
                        {
                            return levelName;
                        }
                    }

                    levelName = parameter.AsValueString();

                    if (!string.IsNullOrWhiteSpace(levelName))
                    {
                        return levelName;
                    }
                }
                catch
                {
                    continue;
                }
            }

            return string.Empty;
        }

        private static string GetLevelNameById(Document document, ElementId levelId)
        {
            if (document == null || levelId == null || levelId == ElementId.InvalidElementId)
            {
                return string.Empty;
            }

            Level level = document.GetElement(levelId) as Level;

            if (level == null)
            {
                return string.Empty;
            }

            return GetSafeText(level.Name);
        }

        private static string GetElementName(Element element)
        {
            if (element == null)
            {
                return string.Empty;
            }

            try
            {
                return GetSafeText(element.Name);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetElementIdText(Element element)
        {
            if (element == null || element.Id == null)
            {
                return string.Empty;
            }

            return element.Id.IntegerValue.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatDouble(double value)
        {
            return value.ToString("0.##########", CultureInfo.InvariantCulture);
        }

        private static string GetSafeText(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            return value;
        }

        private static string MakeSafeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                value = "RevitModel";
            }

            char[] invalidCharacters = Path.GetInvalidFileNameChars();

            for (int i = 0; i < invalidCharacters.Length; i++)
            {
                value = value.Replace(invalidCharacters[i], '_');
            }

            return value;
        }
    }
}
