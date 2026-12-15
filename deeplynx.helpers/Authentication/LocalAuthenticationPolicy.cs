namespace deeplynx.helpers;

public static class LocalAuthenticationPolicy
{
    public static void Validate(bool disabled, string environmentName)
    {
        if (disabled && environmentName != "Development" && environmentName != "Test" && environmentName != "Testing")
            throw new InvalidOperationException("Authentication bypass is restricted to local Development/Test environments");
    }
}
