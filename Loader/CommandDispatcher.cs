using System;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SDK_HD.KTool.Loader
{
    public static class CommandDispatcher
    {
        internal static HotReloadAssemblyStore Store { get; set; }

        public static Result Execute(
            string targetClassName,
            ExternalCommandData data,
            ref string message,
            ElementSet elements)
        {
            HotReloadAssemblyStore store = Store;
            if (store == null)
            {
                message = "KTool.Loader chưa được khởi tạo.";
                return Result.Failed;
            }

            try
            {
                Assembly assembly = store.GetLatestAssembly(out _);
                Type commandType = assembly.GetType(targetClassName, throwOnError: false);
                if (commandType == null)
                {
                    message = "Không tìm thấy lệnh '" + targetClassName + "' trong bản Dim.dll mới nhất.";
                    TaskDialog.Show("KTool Hot-Reload", message);
                    return Result.Failed;
                }

                if (!(Activator.CreateInstance(commandType) is IExternalCommand command))
                {
                    message = "Kiểu '" + targetClassName + "' không triển khai IExternalCommand.";
                    TaskDialog.Show("KTool Hot-Reload", message);
                    return Result.Failed;
                }

                return command.Execute(data, ref message, elements);
            }
            catch (TargetInvocationException ex)
            {
                Exception inner = ex.InnerException ?? ex;
                message = inner.ToString();
                TaskDialog.Show("KTool Hot-Reload", inner.Message);
                return Result.Failed;
            }
            catch (Exception ex)
            {
                message = ex.ToString();
                TaskDialog.Show("KTool Hot-Reload", ex.Message);
                return Result.Failed;
            }
        }
    }
}
