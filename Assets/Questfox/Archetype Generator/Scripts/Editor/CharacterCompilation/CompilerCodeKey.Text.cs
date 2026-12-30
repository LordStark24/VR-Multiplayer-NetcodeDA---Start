using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

namespace QFS.CharacterCompilation
{
    internal sealed partial class CompilerCodeKey
    {
        private static readonly OpCode?[] OneByte = new OpCode?[256];
        private static readonly OpCode?[] TwoByte = new OpCode?[256];

        static CompilerCodeKey()
        {
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var code = (OpCode)field.GetValue(null);
                ushort value = (ushort)code.Value;
                if (code.Size == 1) OneByte[value] = code;
                else TwoByte[value & 0xff] = code;
            }
        }

        private void Instructions(MethodBase method, byte[] il, StringBuilder text)
        {
            var module = method.Module;
            var typeArguments = method.DeclaringType != null && method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
            var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
            int at = 0;
            while (at < il.Length)
            {
                var code = il[at] == 0xFE ? TwoByte[il[at + 1]] : OneByte[il[at]];
                if (code == null) throw new InvalidOperationException($"unknown IL opcode 0x{il[at]:X2} at {at} in {Describe(method)}");
                at += code.Value.Size;
                text.Append(' ').Append(code.Value.Name);
                switch (code.Value.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        text.Append(':').Append(il[at]);
                        at += 1;
                        break;
                    case OperandType.InlineVar:
                        text.Append(':').Append(BitConverter.ToInt16(il, at));
                        at += 2;
                        break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                        text.Append(':').Append(BitConverter.ToInt32(il, at));
                        at += 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        text.Append(':').Append(BitConverter.ToInt64(il, at));
                        at += 8;
                        break;
                    case OperandType.InlineSwitch:
                        int targets = BitConverter.ToInt32(il, at);
                        at += 4;
                        for (int k = 0; k < targets; k++, at += 4) text.Append(':').Append(BitConverter.ToInt32(il, at));
                        break;
                    case OperandType.InlineString:
                        text.Append(":\"").Append(module.ResolveString(BitConverter.ToInt32(il, at))).Append('"');
                        at += 4;
                        break;
                    case OperandType.InlineSig:
                        text.Append(':').Append(BitConverter.ToString(module.ResolveSignature(BitConverter.ToInt32(il, at))));
                        at += 4;
                        break;
                    default:
                        var member = module.ResolveMember(BitConverter.ToInt32(il, at), typeArguments, methodArguments);
                        text.Append(':').Append(Describe(member));
                        Follow(member, code.Value);
                        at += 4;
                        break;
                }
            }
        }

        private static string Shape(Type type)
        {
            var text = new StringBuilder(Name(type)).Append('|').Append(type.Attributes).Append('|').Append(Name(type.BaseType));
            foreach (string contract in type.GetInterfaces().Select(Name).OrderBy(name => name, StringComparer.Ordinal)) text.Append(" implements:").Append(contract);
            AppendAttributes(text, type.GetCustomAttributesData());
            foreach (var field in type.GetFields(Declared).Where(field => field.IsLiteral || IsSerialized(field)).OrderBy(field => field.MetadataToken))
            {
                text.Append(" field:").Append(field.Attributes).Append(':').Append(Name(field.FieldType)).Append(':').Append(field.Name);
                AppendAttributes(text, field.GetCustomAttributesData());
                if (field.IsLiteral) text.Append('=').Append(field.GetRawConstantValue());
            }
            return text.ToString();
        }

        private static void AppendAttributes(StringBuilder text, IEnumerable<CustomAttributeData> attributes)
        {
            foreach (string attribute in attributes.Select(attribute => attribute.ToString()).OrderBy(attribute => attribute, StringComparer.Ordinal))
                text.Append(" [").Append(attribute).Append(']');
        }

        private static void AppendClause(StringBuilder text, ExceptionHandlingClause clause)
        {
            text.Append(" clause:").Append(clause.Flags).Append(':').Append(clause.TryOffset).Append(',').Append(clause.TryLength)
                .Append(',').Append(clause.HandlerOffset).Append(',').Append(clause.HandlerLength);
            if (clause.Flags == ExceptionHandlingClauseOptions.Clause) text.Append(':').Append(Name(clause.CatchType));
            else if (clause.Flags == ExceptionHandlingClauseOptions.Filter) text.Append(':').Append(clause.FilterOffset);
        }

        private static string Describe(MemberInfo member)
        {
            switch (member)
            {
                case MethodBase method:
                    string generic = method.IsGenericMethod ? "<" + string.Join(",", method.GetGenericArguments().Select(Name)) + ">" : string.Empty;
                    string returns = method is MethodInfo info ? Name(info.ReturnType) + " " : string.Empty;
                    return returns + Name(method.DeclaringType) + "::" + method.Name + generic + "(" + string.Join(",", method.GetParameters().Select(parameter => Name(parameter.ParameterType))) + ")";
                case FieldInfo field:
                    return Name(field.FieldType) + " " + Name(field.DeclaringType) + "::" + field.Name;
                case Type type:
                    return Name(type);
                default:
                    return member.ToString();
            }
        }

        private static string Name(Type type) => type == null ? "-" : type.FullName ?? type.ToString();
    }
}
