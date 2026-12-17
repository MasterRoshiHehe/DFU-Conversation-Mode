using System; using ConversationMode;
class T { static void Main(string[] a){ foreach (var l in System.IO.File.ReadAllLines(a[0])) { bool c = l.StartsWith("~"); string s = c ? l.Substring(1) : l; string r = KhajiitSpeech.Convert(s, c); if (r != s) Console.WriteLine(s + "\n   -> " + r); } } }
