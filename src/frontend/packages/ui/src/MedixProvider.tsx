import type { ReactNode } from 'react';
import { App, ConfigProvider, type ThemeConfig } from 'antd';
import arEG from 'antd/locale/ar_EG';
import { colors, fontFamily } from './tokens';

export const medixTheme: ThemeConfig = {
  token: {
    colorPrimary: colors.primary,
    colorLink: colors.primary,
    colorSuccess: colors.success,
    colorWarning: colors.warning,
    colorError: colors.danger,
    colorInfo: colors.info,
    colorTextBase: colors.navy,
    colorBgLayout: colors.pageBg,
    fontFamily,
    fontSize: 14,
    borderRadius: 8,
  },
  components: {
    Layout: {
      siderBg: colors.navy,
      headerBg: colors.white,
      bodyBg: colors.pageBg,
    },
    Menu: {
      darkItemBg: colors.navy,
      darkSubMenuItemBg: colors.navy,
      darkItemSelectedBg: colors.primary,
      darkItemColor: colors.mintDark,
    },
    Button: {
      primaryShadow: 'none',
    },
  },
};

/** Arabic RTL + Medix theme for every Medix app. */
export function MedixProvider({ children }: { children: ReactNode }) {
  return (
    <ConfigProvider direction="rtl" locale={arEG} theme={medixTheme}>
      <App>{children}</App>
    </ConfigProvider>
  );
}
