using System;
using System.Text;
using DeskCard;

internal static class CheckModel
{
    public static void Main()
    {
        if (TaskCategoryModel.Predict(null) != null) throw new Exception("null input");
        string input;
        while ((input = Console.ReadLine()) != null)
        {
            string message = Encoding.UTF8.GetString(Convert.FromBase64String(input));
            Console.WriteLine(TaskCategoryModel.Predict(message) ?? "-");
        }
    }
}
