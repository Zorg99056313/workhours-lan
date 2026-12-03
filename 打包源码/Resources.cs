// 内嵌图标访问（编译时用 /resource:AppIcon.ico,AppIcon.ico 嵌入）
using System;
using System.Drawing;
using System.IO;
using System.Reflection;

namespace Properties
{
    internal static class Resources
    {
        static Icon cached;
        static bool tried;

        internal static Icon AppIcon
        {
            get
            {
                if (tried) return cached;
                tried = true;
                try
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    using (Stream s = asm.GetManifestResourceStream("AppIcon.ico"))
                    {
                        if (s != null) cached = new Icon(s, 32, 32);
                    }
                }
                catch { cached = null; }
                return cached;
            }
        }
    }
}
