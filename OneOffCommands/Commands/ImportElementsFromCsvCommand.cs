using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using OneOffCommands.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace OneOffCommands.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class ImportElementsFromCsvCommand : IExternalCommand
    {
        private const string DialogTitle = "Import Elements From CSV";
        private const string TargetParameterValue = "АР";
        private static readonly Guid TargetParameterGuid = new Guid("eaa57141-68d3-4f89-8272-246328f8e77b");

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

                string importFilePath = SelectInputCsvFile();

                if (string.IsNullOrWhiteSpace(importFilePath))
                {
                    return Result.Cancelled;
                }

                SimpleCsvTable table = SimpleCsvHelper.ReadFileWithHeader(importFilePath);
                string validationMessage = ValidateRequiredHeaders(table);

                if (!string.IsNullOrWhiteSpace(validationMessage))
                {
                    message = validationMessage;
                    Autodesk.Revit.UI.TaskDialog.Show(DialogTitle, validationMessage);
                    return Result.Failed;
                }

                string reportFilePath = BuildReportFilePath(importFilePath);
                int processedCount = 0;
                int successCount = 0;
                int failureCount = 0;

                using (StreamWriter reportWriter = SimpleCsvHelper.CreateUtf8Writer(reportFilePath))
                {
                    // Report columns are fixed so the user can quickly review import results in Excel.
                    SimpleCsvHelper.WriteRow(
                        reportWriter,
                        "UniqueId",
                        "ElementId",
                        "Status",
                        "Message");

                    for (int i = 0; i < table.Rows.Count; i++)
                    {
                        Dictionary<string, string> row = table.Rows[i];
                        string manualMatch = SimpleCsvHelper.GetValue(row, "ManualMatch").Trim();

                        // Only rows explicitly marked by the user are allowed to change the Revit model.
                        if (manualMatch != "1")
                        {
                            continue;
                        }

                        processedCount++;
                        ImportReportRow reportRow = ProcessImportRow(document, row);

                        if (reportRow.Status == "SUCCESS")
                        {
                            successCount++;
                        }
                        else
                        {
                            failureCount++;
                        }

                        SimpleCsvHelper.WriteRow(
                            reportWriter,
                            reportRow.UniqueId,
                            reportRow.ElementId,
                            reportRow.Status,
                            reportRow.Message);
                    }
                }

                Autodesk.Revit.UI.TaskDialog.Show(
                    DialogTitle,
                    "Import completed." + Environment.NewLine +
                    "Processed rows: " + processedCount + Environment.NewLine +
                    "Success: " + successCount + Environment.NewLine +
                    "Failed: " + failureCount + Environment.NewLine +
                    "Report file:" + Environment.NewLine + reportFilePath);

                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = exception.Message;
                Autodesk.Revit.UI.TaskDialog.Show(DialogTitle, "Import failed:" + Environment.NewLine + exception.Message);
                return Result.Failed;
            }
        }

        private static string SelectInputCsvFile()
        {
            using (System.Windows.Forms.OpenFileDialog dialog = new System.Windows.Forms.OpenFileDialog())
            {
                dialog.Title = "Select CSV import file";
                dialog.Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*";
                dialog.Multiselect = false;
                dialog.RestoreDirectory = true;

                System.Windows.Forms.DialogResult result = dialog.ShowDialog();

                if (result != System.Windows.Forms.DialogResult.OK)
                {
                    return string.Empty;
                }

                return dialog.FileName;
            }
        }

        private static string ValidateRequiredHeaders(SimpleCsvTable table)
        {
            string[] requiredHeaders =
            {
                "UniqueId",
                "ElementId",
                "Category",
                "TypeName",
                "ManualMatch"
            };

            for (int i = 0; i < requiredHeaders.Length; i++)
            {
                if (!SimpleCsvHelper.HasHeader(table, requiredHeaders[i]))
                {
                    return "Required CSV column is missing: " + requiredHeaders[i];
                }
            }

            return string.Empty;
        }

        private static ImportReportRow ProcessImportRow(Document document, Dictionary<string, string> row)
        {
            string uniqueId = SimpleCsvHelper.GetValue(row, "UniqueId").Trim();
            string csvElementId = SimpleCsvHelper.GetValue(row, "ElementId").Trim();

            try
            {
                if (string.IsNullOrWhiteSpace(uniqueId))
                {
                    return new ImportReportRow(uniqueId, csvElementId, "EXCEPTION", "UniqueId is empty.");
                }

                Element element = document.GetElement(uniqueId);

                if (element == null)
                {
                    return new ImportReportRow(uniqueId, csvElementId, "NOT_FOUND", "Element was not found by UniqueId.");
                }

                string elementId = GetElementIdText(element);
                string csvCategory = SimpleCsvHelper.GetValue(row, "Category").Trim();
                string currentCategory = GetCategoryName(element);

                if (!string.Equals(currentCategory, csvCategory, StringComparison.Ordinal))
                {
                    return new ImportReportRow(
                        uniqueId,
                        elementId,
                        "CATEGORY_MISMATCH",
                        "CSV Category='" + csvCategory + "', current Category='" + currentCategory + "'.");
                }

                string csvTypeName = SimpleCsvHelper.GetValue(row, "TypeName").Trim();
                string currentTypeName = GetTypeName(document, element);

                if (!string.Equals(currentTypeName, csvTypeName, StringComparison.Ordinal))
                {
                    return new ImportReportRow(
                        uniqueId,
                        elementId,
                        "TYPE_MISMATCH",
                        "CSV TypeName='" + csvTypeName + "', current TypeName='" + currentTypeName + "'.");
                }

                Parameter parameter = element.get_Parameter(TargetParameterGuid);

                if (parameter == null)
                {
                    return new ImportReportRow(uniqueId, elementId, "PARAMETER_NOT_FOUND", "Shared parameter was not found on the element.");
                }

                if (parameter.IsReadOnly)
                {
                    return new ImportReportRow(uniqueId, elementId, "READ_ONLY_PARAMETER", "Shared parameter is read-only.");
                }

                if (parameter.StorageType != StorageType.String)
                {
                    return new ImportReportRow(
                        uniqueId,
                        elementId,
                        "WRONG_STORAGE_TYPE",
                        "Parameter StorageType is " + parameter.StorageType + ", expected String.");
                }

                SetParameterValue(document, parameter);

                return new ImportReportRow(uniqueId, elementId, "SUCCESS", "Parameter value was set to '" + TargetParameterValue + "'.");
            }
            catch (Exception exception)
            {
                return new ImportReportRow(uniqueId, csvElementId, "EXCEPTION", exception.Message);
            }
        }

        private static void SetParameterValue(Document document, Parameter parameter)
        {
            Transaction transaction = null;

            try
            {
                // This is the only model-changing operation in the import workflow.
                // If this value must change later, edit TargetParameterValue at the top of this class.
                transaction = new Transaction(document, "Set architectural shared parameter");
                transaction.Start();
                parameter.Set(TargetParameterValue);
                transaction.Commit();
            }
            catch
            {
                if (transaction != null && transaction.GetStatus() == TransactionStatus.Started)
                {
                    transaction.RollBack();
                }

                throw;
            }
        }

        private static string BuildReportFilePath(string importFilePath)
        {
            string directoryPath = Path.GetDirectoryName(importFilePath);
            string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(importFilePath);
            string timeStamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string reportFileName = fileNameWithoutExtension + "_import_report_" + timeStamp + ".csv";

            return Path.Combine(directoryPath, reportFileName);
        }

        private static string GetCategoryName(Element element)
        {
            if (element == null || element.Category == null || element.Category.Name == null)
            {
                return string.Empty;
            }

            return element.Category.Name;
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

                if (typeElement == null || typeElement.Name == null)
                {
                    return string.Empty;
                }

                return typeElement.Name;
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

        private sealed class ImportReportRow
        {
            public ImportReportRow(string uniqueId, string elementId, string status, string message)
            {
                UniqueId = uniqueId ?? string.Empty;
                ElementId = elementId ?? string.Empty;
                Status = status ?? string.Empty;
                Message = message ?? string.Empty;
            }

            public string UniqueId { get; private set; }

            public string ElementId { get; private set; }

            public string Status { get; private set; }

            public string Message { get; private set; }
        }
    }
}
