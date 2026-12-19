using System;
using System.Security.Cryptography;
using Dorbit.Framework.Contracts.Cryptograpy;
using Dorbit.Framework.Utils.Cryptography;

namespace Dorbit.Framework.Extensions;

public static class CryptographyExtensions
{
    public static string GetDecryptedValue(this ProtectedProperty property)
    {
        return property.GetDecryptedValue(FrameworkModule.AesHelper);
    }

    public static string GetDecryptedValue(this ProtectedProperty property, byte[] key)
    {
        return property.GetDecryptedValue(key, HashAlgorithmName.SHA1);
    }

    public static string GetDecryptedValue(this ProtectedProperty property, byte[] key, HashAlgorithmName hashAlgorithm)
    {
        return property.GetDecryptedValue(new AesHelper(key) { HashAlgorithm = hashAlgorithm });
    }

    public static string GetDecryptedValue(this ProtectedProperty property, AesHelper aesHelper)
    {
        var algorithmName = property.GetHashAlgorithmName();
        if (algorithmName.Name?.ToLower() == "none")
        {
            return property.Value;
        }

        var encryptedText = Convert.FromBase64String(property.Value);
        var decryptedText = aesHelper.Decrypt(encryptedText);
        return decryptedText.TrimAes().ToStringUtf8();
    }

    public static ProtectedProperty GetEncryptedValue(this string value)
    {
        return value.GetEncryptedValue(FrameworkModule.AesHelper);
    }

    public static ProtectedProperty GetEncryptedValue(this string value, byte[] key)
    {
        return value.GetEncryptedValue(key, HashAlgorithmName.SHA1);
    }

    public static ProtectedProperty GetEncryptedValue(this string value, byte[] key, HashAlgorithmName hashAlgorithm)
    {
        return value.GetEncryptedValue(new AesHelper(key) { HashAlgorithm = hashAlgorithm });
    }

    public static ProtectedProperty GetEncryptedValue(this string value, AesHelper aesHelper)
    {
        return new ProtectedProperty()
        {
            Iterations = aesHelper.Iterations,
            Algorithm = nameof(aesHelper.HashAlgorithm),
            Value = Convert.ToBase64String(aesHelper.Encrypt(value))
        };
    }
}